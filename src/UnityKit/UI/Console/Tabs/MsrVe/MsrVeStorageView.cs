using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Cluster -> OpenZFS Storage Pools (<c>zpool</c> + <c>2U VDEV Shelves</c> + <c>ZVOL Datasets</c>) inside Tab 3 (MSR-VE):
    ///   - Pool-level topology configuration (<c>RAIDZ1</c>, <c>RAIDZ2</c>, <c>Mirrors</c>, <c>Stripe</c>) inherited automatically by member VDEV shelves
    ///   - Wordless visual Pool Pressure gauges: Dual-Layer <c>Written + Reserved</c> bar with <c>80%</c> ZFS CoW metaslab tick,
    ///     Over-Reservation cap, live hover Drain impact projection, and <c>75%</c> zero-lag I/O knee tick
    ///   - Interactive VDEV health chiclets (<c>[■][■][■]</c>) on every <c>zpool</c> card
    ///   - Whole Pool-level <c>ZVOL</c> dataset rows (zero per-server shard clutter) + 8-bay physical NVMe VDEV drawer
    /// </summary>
    internal sealed class MsrVeStorageView
    {
        private enum StorageFilterKind : byte
        {
            All = 0,
            StripeOnly = 1,
            Issues = 2,
            Maintenance = 3,
            Protected = 4
        }

        private enum StorageGroupMode : byte
        {
            ByPool = 0,
            Flat = 1,
            ByRack = 2
        }

        private struct PoolZvolRow
        {
            public bool IsRdDataset;
            public int ContractId;
            public string Label;
            public string PreferredPool;
            public float ShareInThisPool;
            public float WrittenTb;
            public float QuotaTb;
            public int StripedVdevCount;
            public bool IsMoving;
            public float MoveProgress01;
            public float MoveRateGBps;
            public string MovingToPoolDisplay;
            public bool NeedsResync;
            public bool AwaitingReplicaFailover;
            public bool IsQuiesced;
            public bool IsCompacting;
            public MsrWorkloadPhase WorkloadPhase;
            public MsrHostingPathKind HostingPath;
        }

        private sealed class PoolBucket
        {
            public string PoolKey = string.Empty; // "" for Default zpool, sanitized name for custom zpools
            public string DisplayName = MsrStorageArrayMath.DefaultPoolLabel;
            public bool IsDefaultPool = true;
            public MsrRaidMode VdevMode = MsrRaidMode.Raid5;
            public readonly List<MsrGroupMemberSnapshot> Members = new List<MsrGroupMemberSnapshot>(12);
            public readonly List<MsrGroupMemberSnapshot> AllPoolMembers = new List<MsrGroupMemberSnapshot>(12);
            public readonly List<PoolZvolRow> Zvols = new List<PoolZvolRow>(8);
            public int TotalMemberCount;
            public int TotalSsdCount;
            public int OnlineActiveCount;
            public int OnlineActivePopulatedCount;
            public int MaintCount;
            public float UsableTb;
            public float LiveTb;
            public float ReservedTb;
            public float ActiveOnlyUsableTb;
            public float EffectiveIoGbps;
            public float LiveIoGbps;
            public float LiveReadIoGbps;
            public float LiveWriteIoGbps;
            public float ActiveTxgFlushGBps;
            public float WorstDelayMs;
            public int InitVdevCount;
            public float InitProgressSum;
            public float InitRateSum;
            public int ResilverVdevCount;
            public float ResilverProgressSum;
            public float ResilverRateSum;
            public int DrainingVdevCount;
            public float DrainingProgressSum;
            public string PendingPoolMoveDisplay = string.Empty;
            public int MovingZvolCount;
            public float MovingProgressSum;
            public float MovingRateSum;
            public string DrainingToPoolDisplay = string.Empty;
            public bool HasAnyHostedData;
            public bool HasOfflineVdev;
            public bool HasFullVdev;
            public bool HasDegradedVdev;
            public bool HasFailedDrive;
            public bool HasResilveringVdev;
            public bool HasInitializingVdev;
            public bool HasUnderWidthVdev;
            public bool HasAlert;

            // Stage 2 (ZFS Replication) & Stage 3 (Multi-Host HA RF=2/RF=3) telemetry
            public MsrStoragePoolRedundancyMode RedundancyMode = MsrStoragePoolRedundancyMode.SingleHostOpenZfs;
            public string ReplicaTargetStored = string.Empty;
            public int SnapshotRpoSeconds = 60;
            public bool AutoFailoverEnabled;
            public bool IsReplicaTarget;
            public float ReplicaReservedTb;
            public MsrZpoolReplicationState ReplicationState;
            public int DistinctRackCount;
            public int DistinctWiredPowerFeedCount;
            public int UnwiredShelfCount;
            public MsrHaFaultDomainStatus HaFaultStatus = MsrHaFaultDomainStatus.SingleHost;
            public int HealingHaCopyCount;
            public int MissingHaCopyCount;
            public float HaDirtyGbSum;
            public bool HasAwaitingReplicaFailover;
            public bool HasFaultedOrOfflineWorkload;
            public readonly List<PoolBucket> IncomingReplicaSources = new List<PoolBucket>(4);

            public float MovableLiveTb => Zvols.Count > 0 ? Mathf.Max(0f, LiveTb - ReplicaReservedTb) : 0f;
        }

        private sealed class RackBucket
        {
            public MsrRackSnapshot Rack;
            public readonly List<MsrGroupMemberSnapshot> Members = new List<MsrGroupMemberSnapshot>(8);
            public float UsableTb;
            public float LiveTb;
            public float ReservedTb;
            public bool HasAlert;
        }

        private readonly List<MsrGroupMemberSnapshot> _storageMembers = new List<MsrGroupMemberSnapshot>(24);
        private readonly List<MsrGroupMemberSnapshot> _filteredMembers = new List<MsrGroupMemberSnapshot>(24);
        private readonly List<MsrGroupMemberSnapshot> _batchScopeMembers = new List<MsrGroupMemberSnapshot>(24);
        private readonly List<MsrGroupMemberSnapshot> _healthySiblings = new List<MsrGroupMemberSnapshot>(16);
        private readonly HashSet<long> _selectedBatchIds = new HashSet<long>();
        private readonly HashSet<long> _vdevCountScratch = new HashSet<long>();
        private readonly HashSet<long> _domainRackScratch = new HashSet<long>();
        private readonly HashSet<int> _domainPowerScratch = new HashSet<int>();
        private readonly List<long> _batchRefIdScratch = new List<long>(24);
        private readonly List<MsrStorageServer> _batchSrvScratch = new List<MsrStorageServer>(24);

        private readonly List<RackBucket> _rackBuckets = new List<RackBucket>(8);
        private readonly List<RackBucket> _bucketPool = new List<RackBucket>(8);
        private readonly Dictionary<long, RackBucket> _bucketLookup = new Dictionary<long, RackBucket>(8);
        private readonly HashSet<long> _collapsedRackIds = new HashSet<long>();

        private readonly List<PoolBucket> _poolBuckets = new List<PoolBucket>(6);
        private readonly List<PoolBucket> _poolBucketPool = new List<PoolBucket>(6);
        private readonly Dictionary<string, PoolBucket> _poolBucketLookup = new Dictionary<string, PoolBucket>(6, StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _knownCustomPools = new List<string>(8);
        private readonly HashSet<string> _collapsedPoolKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private readonly MsrTableColumn[] _serverCols = new MsrTableColumn[9];
        private readonly MsrTableColumn[] _zvolCols = new MsrTableColumn[5];
        private readonly MsrTableColumn[] _replInCols = new MsrTableColumn[5];
        private readonly MsrAction[] _rowActions = new MsrAction[6];

        private readonly byte[] _bayTierScratch = new byte[8];
        private readonly bool[] _bayOccScratch = new bool[8];
        private readonly bool[] _bayHealthyScratch = new bool[8];

        private long _selectedStorageRefId;
        private long _lastScopeId;
        private string _lastGroupName = string.Empty;
        private StorageGroupMode _groupMode = StorageGroupMode.ByPool;
        private StorageFilterKind _filter = StorageFilterKind.All;
        private bool _scrollToDrawerPending;
        private int _clusterHaPoolCount;
        private int _clusterReplPrimaryCount;
        private int _clusterReplBackupCount;
        private int _clusterAwaitingFailoverCount;
        private float _clusterHaLiveTb;
        private float _clusterHaAllocTb;

        // Selection requested from outside (Hardware tab jump, preview shots). Applied by the next Draw, after its
        // "different cluster or site" reset, which would otherwise wipe it on the first visit.
        private bool _hasPendingSelect;
        private long _pendingSelectRefId;
        private string _pendingSelectGroup = string.Empty;
        private StorageGroupMode _pendingPreviewGroupMode;
        private List<long> _pendingPreviewChecked;

        private int _distinctZvolCount;
        private int _totalDefinedPoolCount = 1;
        private int _pendingOpenDrainPoolIdx = -1;
        private int _pendingOpenTopoPoolIdx = -1;
        private int _pendingOpenMorePoolIdx = -1;
        private int _pendingOpenReplPoolIdx = -1;
        private string _pendingCreatedToast;
        private Vector4 _pendingToastCol = MsrImGuiStyle.StatusOk;

        // Immediate-mode 1-frame hover Drain impact preview state (zero allocations, instant 60 FPS visual feedback)
        private long _prevHoveredRowDrainRefId;
        private long _currHoveredRowDrainRefId;
        private bool _prevHoveredBatchDrain;
        private bool _currHoveredBatchDrain;
        private string _prevHoveredDrainDstPoolKey;
        private string _currHoveredDrainDstPoolKey;
        private float _prevHoveredDrainAddLiveTb;
        private float _currHoveredDrainAddLiveTb;

        public void Reset()
        {
            _selectedStorageRefId = 0L;
            _lastScopeId = 0L;
            _lastGroupName = string.Empty;
            _selectedBatchIds.Clear();
            _collapsedRackIds.Clear();
            _collapsedPoolKeys.Clear();
            _pendingOpenDrainPoolIdx = -1;
            _pendingOpenTopoPoolIdx = -1;
            _pendingOpenMorePoolIdx = -1;
            _pendingOpenReplPoolIdx = -1;
            _pendingCreatedToast = null;
            _groupMode = StorageGroupMode.ByPool;
            _filter = StorageFilterKind.All;
            _scrollToDrawerPending = false;
            _hasPendingSelect = false;
            _pendingPreviewChecked = null;
            _prevHoveredRowDrainRefId = 0L;
            _currHoveredRowDrainRefId = 0L;
            _prevHoveredBatchDrain = false;
            _currHoveredBatchDrain = false;
            _prevHoveredDrainDstPoolKey = null;
            _currHoveredDrainDstPoolKey = null;
            _prevHoveredDrainAddLiveTb = 0f;
            _currHoveredDrainAddLiveTb = 0f;
        }

        public bool TryHandleEscape()
        {
            if (_selectedStorageRefId != 0L)
            {
                _selectedStorageRefId = 0L;
                return true;
            }
            if (_selectedBatchIds.Count > 0)
            {
                _selectedBatchIds.Clear();
                return true;
            }
            return false;
        }

        internal void SelectServerForPreview(long storageRefId, string groupName)
        {
            _hasPendingSelect = true;
            _pendingSelectRefId = storageRefId;
            _pendingSelectGroup = groupName ?? string.Empty;
        }

        /// <summary>UiPreview only: grouping (0 = by zpool, 1 = flat, 2 = by rack), checked shelves, and a popup of the first pool ("more", "move", "layout").</summary>
        internal void SetPreviewLayout(int groupMode, List<long> checkedRefIds, string openPopup = null)
        {
            _pendingOpenMorePoolIdx = openPopup == "more" ? 0 : -1;
            _pendingOpenDrainPoolIdx = openPopup == "move" ? 0 : -1;
            _pendingOpenTopoPoolIdx = openPopup == "layout" ? 0 : -1;
            _pendingPreviewGroupMode = (StorageGroupMode)groupMode;
            _pendingPreviewChecked = checkedRefIds ?? new List<long>(0);
        }

        private void ApplyPendingSelection(string groupName)
        {
            if (_pendingPreviewChecked != null)
            {
                _groupMode = _pendingPreviewGroupMode;
                _selectedBatchIds.Clear();
                for (int i = 0; i < _pendingPreviewChecked.Count; i++)
                    _selectedBatchIds.Add(_pendingPreviewChecked[i]);
                _pendingPreviewChecked = null;
            }

            if (!_hasPendingSelect) return;
            _hasPendingSelect = false;
            if (!string.Equals(_pendingSelectGroup, groupName ?? string.Empty, StringComparison.OrdinalIgnoreCase)) return;
            _selectedStorageRefId = _pendingSelectRefId;
            _scrollToDrawerPending = _pendingSelectRefId != 0L && !MsrUiRuntime.IsPreviewMode;
        }

        public void Draw(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            MsrGroupSnapshot grp,
            ref MsrTimedBanner feedback)
        {
            if (snap == null || grp == null) return;

            if (!string.IsNullOrEmpty(_pendingCreatedToast))
            {
                feedback.Show(_pendingCreatedToast, 4.2f, _pendingToastCol);
                _pendingCreatedToast = null;
                _pendingToastCol = MsrImGuiStyle.StatusOk;
            }

            _prevHoveredRowDrainRefId = _currHoveredRowDrainRefId;
            _prevHoveredBatchDrain = _currHoveredBatchDrain;
            _prevHoveredDrainDstPoolKey = _currHoveredDrainDstPoolKey;
            _prevHoveredDrainAddLiveTb = _currHoveredDrainAddLiveTb;
            _currHoveredRowDrainRefId = 0L;
            _currHoveredBatchDrain = false;
            _currHoveredDrainDstPoolKey = null;
            _currHoveredDrainAddLiveTb = 0f;

            if (_lastScopeId != snap.ScopeId || !string.Equals(_lastGroupName, grp.GroupName, StringComparison.OrdinalIgnoreCase))
            {
                _lastScopeId = snap.ScopeId;
                _lastGroupName = grp.GroupName ?? string.Empty;
                _selectedStorageRefId = 0L;
                _selectedBatchIds.Clear();
                _collapsedPoolKeys.Clear();
                _filter = StorageFilterKind.All;
                _scrollToDrawerPending = false;
            }
            ApplyPendingSelection(grp.GroupName);

            if (ctx.ViewOnly)
            {
                if (ctx.ZpoolCreatePopup.IsOpen) ctx.ZpoolCreatePopup.Close();
                if (ctx.ZpoolTopologyPopup.IsOpen) ctx.ZpoolTopologyPopup.Close();
                if (ctx.ZpoolReplicationPopup.IsOpen) ctx.ZpoolReplicationPopup.Close();
            }

            _storageMembers.Clear();
            for (int i = 0; i < grp.Members.Count; i++)
            {
                if (grp.Members[i].Unit.Kind == MsrUnitKind.Storage2U)
                    _storageMembers.Add(grp.Members[i]);
            }

            PruneStaleSelections();

            MsrGroupAllocation alloc = MsrHypervisorEngine.ComputeGroupAllocation(snap, grp.GroupName);
            float thin = MsrHypervisorEngine.GetGroupSanThinRatio(snap.ScopeId, grp.GroupName);
            float virtCapTb = grp.OnlineStorageTb * thin;

            float worstDelay = 0f;
            float sumLiveIo = 0f;
            float sumArrayLiveTb = 0f;
            float sumArrayAllocTb = 0f;
            int movingServerCount = 0;
            int stripeOnlyCount = 0;
            int issueCount = 0;
            int maintCount = 0;
            int totalSsdCount = 0;
            int failedSsdCount = 0;
            int highCowCount = 0;
            int initVdevCount = 0;

            for (int i = 0; i < _storageMembers.Count; i++)
            {
                MsrGroupMemberSnapshot m = _storageMembers[i];
                MsrUnitSnapshot u = m.Unit;
                float shelfDelay = u.ArraySanIoDelayMs + u.ArraySanReplicationDelayMs;
                if (shelfDelay > worstDelay) worstDelay = shelfDelay;
                sumLiveIo += u.ArrayLiveIoGbps;
                sumArrayLiveTb += u.ArrayLiveUsedTb;
                sumArrayAllocTb += u.ArrayAllocatedTb;
                totalSsdCount += u.SsdCount;
                failedSsdCount += u.FailedDriveCount;
                if (u.ArrayHasMovingVolume) movingServerCount++;
                if (u.ArrayMode == MsrRaidMode.Jbod) stripeOnlyCount++;
                if (HasServerIssue(m.Rack, u)) issueCount++;
                if (u.IsDraining || u.IsInMaintenance) maintCount++;
                if (u.ArrayRebuildingBayIndex == MsrStorageArrayState.VdevFormatInitIndex) initVdevCount++;
                float effU = u.ArrayUsableTb > 0.01f ? u.ArrayUsableTb : u.Specs.StorageTb;
                if (effU > 0.01f && (u.ArrayLiveUsedTb / effU) >= MsrStorageArrayMath.ZfsCowOptimalCeilingFrac)
                    highCowCount++;
            }
            if (worstDelay < 0.01f)
                worstDelay = MsrHypervisorEngine.GetGroupSanIoDelayMs(snap.ScopeId, grp.GroupName);

            RebuildKnownCustomPools(snap, grp);

            int protectedShelfCount = 0;
            for (int i = 0; i < _storageMembers.Count; i++)
            {
                if (IsShelfInProtectedPool(snap.ScopeId, grp.GroupName, _storageMembers[i].Unit))
                    protectedShelfCount++;
            }

            if (_filter == StorageFilterKind.StripeOnly && stripeOnlyCount == 0) _filter = StorageFilterKind.All;
            else if (_filter == StorageFilterKind.Issues && issueCount == 0) _filter = StorageFilterKind.All;
            else if (_filter == StorageFilterKind.Maintenance && maintCount == 0) _filter = StorageFilterKind.All;
            else if (_filter == StorageFilterKind.Protected && protectedShelfCount == 0) _filter = StorageFilterKind.All;

            if (_storageMembers.Count > 0)
            {
                BuildFilteredMembers(snap.ScopeId, grp.GroupName);
                BuildPoolBuckets(snap, grp);
                BuildRackBuckets(snap);
            }
            else
            {
                _clusterHaPoolCount = 0;
                _clusterReplPrimaryCount = 0;
                _clusterReplBackupCount = 0;
                _clusterAwaitingFailoverCount = 0;
                _clusterHaLiveTb = 0f;
                _clusterHaAllocTb = 0f;
                _distinctZvolCount = 0;
            }

            int haPoolCount = _clusterHaPoolCount;
            int replPrimaryPoolCount = _clusterReplPrimaryCount;
            int replBackupPoolCount = _clusterReplBackupCount;
            int awaitingFailoverPoolCount = _clusterAwaitingFailoverCount;

            // Use HA-adjusted on-disk VDEV written TB so mirrored RF=2/RF=3 copies never inflate fill > 100%
            // and lost NEEDS RESYNC contracts never falsely inflate physical fill.
            float dispLiveTb = _storageMembers.Count > 0 ? _clusterHaLiveTb : alloc.LiveTotalStorageTb;
            float dispAllocTb = _storageMembers.Count > 0 ? _clusterHaAllocTb : alloc.CommittedStorageTb;
            float clusterPhysFrac = grp.OnlineStorageTb > 0.01f ? (dispLiveTb / grp.OnlineStorageTb) : 0f;
            bool overReserved = virtCapTb > 0.1f && dispAllocTb > virtCapTb + 0.1f;

            // Section header badge
            string hdrBadge;
            Vector4 hdrBadgeCol;
            if (awaitingFailoverPoolCount > 0)
            {
                hdrBadge = "REPLICA FAILOVER";
                hdrBadgeCol = MsrImGuiStyle.StatusErr;
            }
            else if (grp.OfflineArrayCount > 0)
            {
                hdrBadge = "OFFLINE";
                hdrBadgeCol = MsrImGuiStyle.StatusErr;
            }
            else if (initVdevCount > 0)
            {
                hdrBadge = "FORMATTING";
                hdrBadgeCol = MsrImGuiStyle.AccentCyan;
            }
            else if (grp.RebuildingArrayCount > 0)
            {
                hdrBadge = "RESILVERING";
                hdrBadgeCol = MsrImGuiStyle.AccentCyan;
            }
            else if (grp.DegradedArrayCount > 0)
            {
                hdrBadge = "DEGRADED";
                hdrBadgeCol = MsrImGuiStyle.StatusWarn;
            }
            else if (failedSsdCount > 0)
            {
                hdrBadge = "SSD FAULT";
                hdrBadgeCol = MsrImGuiStyle.StatusErr;
            }
            else if (maintCount > 0 && grp.OnlineActiveStorageCount == 0)
            {
                hdrBadge = "MAINTENANCE";
                hdrBadgeCol = MsrImGuiStyle.StatusWarn;
            }
            else if (clusterPhysFrac >= MsrStorageArrayMath.ZfsCowOptimalCeilingFrac || highCowCount > 0)
            {
                hdrBadge = clusterPhysFrac >= 0.995f ? "FULL" : clusterPhysFrac >= MsrStorageArrayMath.ZfsCowWarnCeilingFrac ? "NEARLY FULL" : "LOW SPACE";
                hdrBadgeCol = clusterPhysFrac >= MsrStorageArrayMath.ZfsCowWarnCeilingFrac ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn;
            }
            else if (overReserved)
            {
                hdrBadge = "OVER-RESERVED";
                hdrBadgeCol = MsrImGuiStyle.StatusWarn;
            }
            else if (grp.HasUnprotectedJbodOnly)
            {
                hdrBadge = "NO REDUNDANCY";
                hdrBadgeCol = MsrImGuiStyle.StatusWarn;
            }
            else if (grp.ProtectedStorageCount > 0)
            {
                hdrBadge = "PROTECTED";
                hdrBadgeCol = MsrImGuiStyle.StatusOk;
            }
            else
            {
                hdrBadge = "EMPTY";
                hdrBadgeCol = MsrImGuiStyle.TextMuted;
            }

            string hdrSub = maintCount > 0
                ? $"{grp.OnlineActiveStorageCount}/{grp.StorageCount} active VDEVs · {maintCount} in maint · {totalSsdCount} SSDs · {MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)} usable · {grp.OnlineStorageThroughputGbps:F1} GB/s"
                : $"{grp.OnlineStorageCount}/{grp.StorageCount} online VDEVs · {totalSsdCount} SSDs · {MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)} usable · {grp.OnlineStorageThroughputGbps:F1} GB/s";

            MsrImGuiWidgets.BadgedSectionHeader(
                $"OPENZFS STORAGE POOLS — '{grp.GroupName}'",
                null, // the cards below carry the numbers; the full summary stays on the badge
                hdrBadge,
                hdrBadgeCol,
                hdrSub,
                MsrImGuiStyle.UnitStorage,
                helpCtx: ctx,
                helpTopic: MsrGuideTopicId.ZfsHierarchy);
            ImGui.Spacing();

            if (_storageMembers.Count == 0)
            {
                MsrImGuiWidgets.InfoBox(
                    "VeNoStorageNodesBox",
                    $"No 2U VDEVs assigned to '{grp.GroupName}'",
                    "Assign at least one 2U Storage Server with populated NVMe SSDs — it automatically joins Default zpool as a RAIDZ1 VDEV.",
                    MsrImGuiStyle.TextSecondary,
                    badgeText: "EMPTY ZPOOL",
                    drawFooter: !ctx.ViewOnly ? (Action)(() =>
                    {
                        if (MsrImGuiWidgets.Button("+ Assign 2U VDEV...##VeEmptyAddStor", MsrImGuiStyle.ToneOk))
                            ctx.HardwareAssignPopup.OpenForCluster(snap, grp.GroupName, MsrAssignTypeFilter.Storage);
                    }) : null);
                return;
            }

            int totalZvolCount = _distinctZvolCount;

            // 4-Card OpenZFS KPI Strip
            string drSummary = (haPoolCount > 0 && replPrimaryPoolCount > 0)
                ? $"{haPoolCount} HA · {replPrimaryPoolCount} Repl -> {replBackupPoolCount} Bkp"
                : haPoolCount > 0
                    ? $"{haPoolCount} HA zpool{(haPoolCount == 1 ? "" : "s")} · All healthy"
                    : replPrimaryPoolCount > 0
                        ? $"{replPrimaryPoolCount} Replicated -> {replBackupPoolCount} Bkp"
                        : $"{_totalDefinedPoolCount} zpool{(_totalDefinedPoolCount == 1 ? "" : "s")} · All healthy";

            string healthSub = awaitingFailoverPoolCount > 0 ? $"{awaitingFailoverPoolCount} awaiting replica failover"
                             : grp.OfflineArrayCount > 0 ? $"{grp.OfflineArrayCount} faulted: replace disks"
                             : initVdevCount > 0 ? $"{initVdevCount} initializing"
                             : grp.RebuildingArrayCount > 0 ? $"{grp.RebuildingArrayCount} resilvering"
                             : grp.DegradedArrayCount > 0 ? $"{grp.DegradedArrayCount} degraded: replace disk"
                             : grp.EvictedDriveCount > 0 ? $"{grp.EvictedDriveCount} evicted disk{(grp.EvictedDriveCount == 1 ? "" : "s")}"
                             : failedSsdCount > 0 ? $"{failedSsdCount} failed disk{(failedSsdCount == 1 ? "" : "s")}: replace"
                             : maintCount > 0 ? $"{maintCount} offline (maint)"
                             : grp.HasUnprotectedJbodOnly ? "Stripe: no parity"
                             : drSummary;
            Vector4 healthCol = (awaitingFailoverPoolCount > 0 || grp.OfflineArrayCount > 0) ? MsrImGuiStyle.StatusErr
                              : (grp.DegradedArrayCount > 0 || grp.HasUnprotectedJbodOnly || grp.EvictedDriveCount > 0 || failedSsdCount > 0) ? MsrImGuiStyle.StatusWarn
                              : (initVdevCount > 0 || grp.RebuildingArrayCount > 0) ? MsrImGuiStyle.AccentCyan
                              : MsrImGuiStyle.StatusOk;

            bool effFull = alloc.IsSanFull;
            bool effHigh = !effFull && (alloc.IsSanHigh || clusterPhysFrac >= MsrStorageArrayMath.ZfsCowOptimalCeilingFrac || highCowCount > 0);
            int fullShelfCount = 0;
            for (int i = 0; i < _storageMembers.Count; i++)
            {
                if (_storageMembers[i].Unit.ArrayIsSanFull) { effFull = true; fullShelfCount++; }
                else if (_storageMembers[i].Unit.ArrayIsSanHigh) effHigh = true;
            }
            float physPct = Mathf.Clamp(clusterPhysFrac * 100f, 0f, 999f);
            string capSub = effFull
                ? (fullShelfCount > 0 ? $"{physPct:F0}% live · {fullShelfCount} full VDEV{(fullShelfCount == 1 ? "" : "s")}" : $"{physPct:F0}% live · Full")
                : overReserved
                    ? $"{physPct:F0}% live · OVER-QUOTA ({dispAllocTb:F0}/{virtCapTb:F0} TB)"
                    : effHigh
                        ? $"{physPct:F0}% live · CoW >80%"
                        : $"{physPct:F0}% live · Quota {dispAllocTb:F0}/{virtCapTb:F0} TB";
            Vector4 capCol = effFull ? MsrImGuiStyle.StatusErr
                           : (effHigh || overReserved) ? MsrImGuiStyle.StatusWarn
                           : MsrImGuiStyle.AccentCyan;

            Vector4 ioCol = worstDelay > 15f ? MsrImGuiStyle.StatusErr : worstDelay > 3f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusOk;
            string ioSub = worstDelay > 0.1f
                ? $"Up to +{worstDelay:F0} ms wait"
                : "0 ms I/O wait";

            string volSub = movingServerCount > 0
                ? $"Migrating across {movingServerCount} VDEV{(movingServerCount == 1 ? "" : "s")}"
                : $"Striped on {grp.OnlineActiveStorageCount} active VDEV{(grp.OnlineActiveStorageCount == 1 ? "" : "s")}";
            Vector4 volCol = MsrImGuiStyle.AccentCyan;

            float kpiTextW = (ImGui.GetContentRegionAvail().x - 30f) / 4f - 28f;
            if (ImGui.CalcTextSize(healthSub).x > kpiTextW)
            {
                int cut = healthSub.IndexOf(':');
                if (grp.HasUnprotectedJbodOnly && healthSub.StartsWith("Stripe", StringComparison.Ordinal)) healthSub = "No parity";
                else if (cut > 0) healthSub = healthSub.Substring(0, cut);
                else if (healthSub.EndsWith("All healthy", StringComparison.Ordinal)) healthSub = "All online";
            }
            if (ImGui.CalcTextSize(capSub).x > kpiTextW)
                capSub = effFull ? (fullShelfCount > 0 ? $"{fullShelfCount} full VDEV{(fullShelfCount == 1 ? "" : "s")}" : "Full")
                       : overReserved ? "Over-quota"
                       : effHigh ? "CoW >80%"
                       : $"Quota {dispAllocTb:F0}/{virtCapTb:F0} TB";
            if (movingServerCount > 0 && ImGui.CalcTextSize(volSub).x > kpiTextW)
                volSub = $"{movingServerCount} VDEV{(movingServerCount == 1 ? "" : "s")} migrating";

            MsrImGuiWidgets.KpiStrip(
                new MsrKpiItem("VDEV HEALTH", $"{grp.ProtectedStorageCount}/{grp.OnlineStorageCount} Protected", healthSub, healthCol),
                new MsrKpiItem("WRITTEN / USABLE", $"{MsrHardwareSpecs.FormatStorageTb(dispLiveTb)} / {MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)}", capSub, capCol),
                new MsrKpiItem("THROUGHPUT", $"{sumLiveIo:F1} / {grp.OnlineStorageThroughputGbps:F1} GB/s", ioSub, ioCol),
                new MsrKpiItem("ZVOLS", $"{totalZvolCount} datasets", volSub, volCol));

            ImGui.Spacing();

            // Grouping (By zpool / Flat / By Rack) + Filter Chips + Stationary 'Selected (N)...' + '+ New zpool' + Expand/Collapse
            DrawGroupingAndFilterToolbar(ctx, snap, anchorRack, grp, thin, stripeOnlyCount, issueCount, maintCount, protectedShelfCount, ref feedback);

            ImGui.Spacing();

            // OpenZFS Pools / Flat VDEVs / By Rack (with inline 8-Bay NVMe Drawer right under the owning pool/rack!)
            bool drewDrawerInline = false;
            if (_filteredMembers.Count == 0 && _filter != StorageFilterKind.All)
            {
                if (MsrKit.DataTableEmpty(
                        "No VDEVs match active filter",
                        "Switch back to 'All' to view every 2U VDEV in this cluster.",
                        "Show All VDEVs",
                        MsrTone.Info))
                {
                    _filter = StorageFilterKind.All;
                }
            }
            else if (_groupMode == StorageGroupMode.ByPool)
            {
                drewDrawerInline = DrawByZpoolGroups(ctx, snap, anchorRack, grp, thin, ref feedback);
            }
            else if (_groupMode == StorageGroupMode.Flat)
            {
                DrawVdevShelvesTable(ctx, anchorRack, grp, thin, _filteredMembers, "flat", hideRackInLabel: false, showPoolTag: _totalDefinedPoolCount > 1, ref feedback);
            }
            else
            {
                drewDrawerInline = DrawByRackGroups(ctx, snap, anchorRack, grp, thin, ref feedback);
            }

            // Fallback: render selected 8-Bay NVMe Drawer below flat table or if its pool/rack was collapsed
            if (!drewDrawerInline)
            {
                MsrGroupMemberSnapshot selectedMember = FindStorageMemberByRefId(_selectedStorageRefId);
                if (selectedMember != null)
                {
                    ImGui.Spacing();
                    if (_scrollToDrawerPending)
                    {
                        ImGui.SetScrollHereY(0.22f);
                        _scrollToDrawerPending = false;
                    }
                    DrawVdevShelfDrawer(ctx, snap, anchorRack, grp, selectedMember, thin, ref feedback);
                }
            }
        }

        // =====================================================================
        // TOOLBAR & INLINE '+ NEW ZPOOL' BAR
        // =====================================================================
        private void DrawGroupingAndFilterToolbar(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            MsrGroupSnapshot grp,
            float thin,
            int stripeOnlyCount,
            int issueCount,
            int maintCount,
            int protectedShelfCount,
            ref MsrTimedBanner feedback)
        {
            float sp = ImGui.GetStyle().ItemSpacing.x;

            if (MsrNav.FilterChip($"By zpool ({_poolBuckets.Count})##VeStorByPool_{grp.GroupName}", _groupMode == StorageGroupMode.ByPool))
                _groupMode = StorageGroupMode.ByPool;
            ImGui.SameLine(0f, sp);
            if (MsrNav.FilterChip($"Flat ({_storageMembers.Count})##VeStorFlat_{grp.GroupName}", _groupMode == StorageGroupMode.Flat))
                _groupMode = StorageGroupMode.Flat;
            ImGui.SameLine(0f, sp);
            if (MsrNav.FilterChip($"By Rack ({_rackBuckets.Count})##VeStorByRack_{grp.GroupName}", _groupMode == StorageGroupMode.ByRack))
                _groupMode = StorageGroupMode.ByRack;

            ImGui.SameLine(0f, sp * 1.5f);
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "·");
            ImGui.SameLine(0f, sp * 1.5f);

            if (MsrNav.FilterChip($"All ({_storageMembers.Count})##VeStorFAll_{grp.GroupName}", _filter == StorageFilterKind.All))
                _filter = StorageFilterKind.All;

            if (stripeOnlyCount > 0)
            {
                ImGui.SameLine(0f, sp);
                if (MsrNav.FilterChip($"Stripe ({stripeOnlyCount})##VeStorFJbod_{grp.GroupName}", _filter == StorageFilterKind.StripeOnly))
                    _filter = _filter == StorageFilterKind.StripeOnly ? StorageFilterKind.All : StorageFilterKind.StripeOnly;
            }

            if (issueCount > 0)
            {
                ImGui.SameLine(0f, sp);
                if (MsrNav.FilterChip($"Issues ({issueCount})##VeStorFIss_{grp.GroupName}", _filter == StorageFilterKind.Issues))
                    _filter = _filter == StorageFilterKind.Issues ? StorageFilterKind.All : StorageFilterKind.Issues;
            }

            if (maintCount > 0)
            {
                ImGui.SameLine(0f, sp);
                if (MsrNav.FilterChip($"Maint ({maintCount})##VeStorFMnt_{grp.GroupName}", _filter == StorageFilterKind.Maintenance))
                    _filter = _filter == StorageFilterKind.Maintenance ? StorageFilterKind.All : StorageFilterKind.Maintenance;
            }

            if (protectedShelfCount > 0)
            {
                ImGui.SameLine(0f, sp);
                if (MsrNav.FilterChip($"DR / HA ({protectedShelfCount})##VeStorFProt_{grp.GroupName}", _filter == StorageFilterKind.Protected))
                    _filter = _filter == StorageFilterKind.Protected ? StorageFilterKind.All : StorageFilterKind.Protected;
            }

            // Count currently ticked visible shelves for the stationary 'Selected (N)...' button
            _batchScopeMembers.Clear();
            for (int i = 0; i < _filteredMembers.Count; i++)
            {
                if (_selectedBatchIds.Contains(_filteredMembers[i].Unit.ReferenceId))
                    _batchScopeMembers.Add(_filteredMembers[i]);
            }
            int checkedCount = _batchScopeMembers.Count;

            bool showControls = !ctx.ViewOnly;
            bool showExpCol = (_groupMode == StorageGroupMode.ByPool && _poolBuckets.Count >= 2) ||
                              (_groupMode == StorageGroupMode.ByRack && _rackBuckets.Count >= 2);
            if (!showControls && !showExpCol) return;

            string selBtnText = $"Selected ({checkedCount})...";
            string selBtnLbl = $"{selBtnText}##VeStorSelMenu_{grp.GroupName}";
            string newPoolLbl = $"+ New zpool##VeStorNewPool_{grp.GroupName}";
            const string expText = "Expand All", colText = "Collapse All";
            string expLbl = $"{expText}##VeStorExp_{grp.GroupName}";
            string colLbl = $"{colText}##VeStorCol_{grp.GroupName}";

            // Fixed button width so ticking/unticking shelves NEVER shifts any toolbar button horizontally!
            float rowLeftW = ImGui.GetCursorScreenPos().x + ImGui.GetContentRegionAvail().x - ImGui.GetItemRectMax().x -
                             ImGui.GetStyle().ItemSpacing.x - 6f;
            float selBtnW = showControls ? NaturalButtonWidth("Selected (99)...") : 0f;
            float newPoolW = showControls ? NaturalButtonWidth("+ New zpool") : 0f;
            float ctrlW = showControls ? (selBtnW + sp + newPoolW) : 0f;
            float expW = showExpCol ? NaturalButtonWidth(expText) : 0f;
            float colW = showExpCol ? NaturalButtonWidth(colText) : 0f;
            float btnGap = showControls && showExpCol ? sp : 0f;

            // Tight: one button that expands when anything is collapsed, otherwise collapses
            bool singleExpCol = showExpCol && ctrlW + btnGap + expW + sp + colW > rowLeftW;
            bool anyCollapsed = _groupMode == StorageGroupMode.ByPool ? _collapsedPoolKeys.Count > 0 : _collapsedRackIds.Count > 0;
            float rightW = ctrlW + btnGap + (!showExpCol ? 0f : singleExpCol ? Mathf.Max(expW, colW) : expW + sp + colW);

            if (rightW <= rowLeftW)
            {
                ImGui.SameLine();
                MsrImGuiWidgets.AlignRight(rightW + 4f, minGap: 8f);
            }

            bool drewRight = false;
            if (showControls)
            {
                DrawStationarySelectedMenuButton(ctx, snap, anchorRack, grp, thin, selBtnLbl, selBtnW, checkedCount, ref feedback);
                ImGui.SameLine(0f, sp);
                if (ctx.ControlButton(newPoolLbl, MsrImGuiStyle.ToneOk))
                {
                    OpenCreateZpoolModal(ctx, snap, grp, checkedCount > 0 ? _selectedBatchIds : null);
                }
                if (ImGui.IsItemHovered())
                {
                    string hint = checkedCount > 0
                        ? "Open the Create OpenZFS Pool dialog (pre-selecting empty checked VDEVs)."
                        : "Open the Create OpenZFS Pool dialog to configure pool name, VDEV topology, and optional VDEVs.";
                    MsrImGuiWidgets.SetHoverHint(hint, MsrHintTone.Info, "ZFS POOL");
                }
                drewRight = true;
            }

            if (showExpCol)
            {
                if (drewRight) ImGui.SameLine(0f, sp);
                bool drawExpand = !singleExpCol || anyCollapsed;
                bool drawCollapse = !singleExpCol || !anyCollapsed;
                if (drawExpand && MsrImGuiWidgets.Button(expLbl, MsrImGuiStyle.ToneDark))
                {
                    if (_groupMode == StorageGroupMode.ByPool) _collapsedPoolKeys.Clear();
                    else _collapsedRackIds.Clear();
                }
                if (drawExpand && drawCollapse) ImGui.SameLine(0f, sp);
                if (drawCollapse && MsrImGuiWidgets.Button(colLbl, MsrImGuiStyle.ToneDark))
                {
                    if (_groupMode == StorageGroupMode.ByPool)
                    {
                        for (int b = 0; b < _poolBuckets.Count; b++)
                            _collapsedPoolKeys.Add(_poolBuckets[b].PoolKey);
                    }
                    else
                    {
                        for (int b = 0; b < _rackBuckets.Count; b++)
                            _collapsedRackIds.Add(_rackBuckets[b].Rack.ReferenceId);
                    }
                }
            }
        }

        private void OpenCreateZpoolModal(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrGroupSnapshot grp,
            IReadOnlyCollection<long> preselectRefIds)
        {
            if (ctx == null || snap == null || grp == null) return;
            MsrRaidMode defaultTopo = MsrHypervisorEngine.GetStoragePoolVdevMode(snap.ScopeId, grp.GroupName, string.Empty);
            ctx.ZpoolCreatePopup.Open(
                snap,
                grp.GroupName,
                defaultTopo,
                preselectRefIds,
                onCreated: (createdPool, enrolledCnt) =>
                {
                    _selectedBatchIds.Clear();
                    _groupMode = StorageGroupMode.ByPool;
                    _collapsedPoolKeys.Remove(createdPool);
                    _pendingCreatedToast = enrolledCnt > 0
                        ? $"Created zpool '{createdPool}' with {enrolledCnt} VDEV(s)."
                        : $"Created empty zpool '{createdPool}'.";
                    _pendingToastCol = MsrImGuiStyle.StatusOk;
                });
        }

        private void OpenZpoolTopologyModal(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrGroupSnapshot grp,
            PoolBucket bucket,
            int poolIdx)
        {
            if (ctx == null || snap == null || grp == null || bucket == null) return;
            ctx.ZpoolTopologyPopup.Open(
                snap,
                grp.GroupName,
                bucket.PoolKey,
                bucket.VdevMode,
                onMoveDataRequested: () => _pendingOpenDrainPoolIdx = poolIdx,
                onCreatePoolRequested: () => OpenCreateZpoolModal(ctx, snap, grp, preselectRefIds: null),
                onApplied: (msg, col) =>
                {
                    _pendingCreatedToast = msg;
                    _pendingToastCol = col;
                });
        }

        // =====================================================================
        // STATIONARY TOP-TOOLBAR 'Selected (N)...' ACTION MENU (Zero Bottom Bar)
        // =====================================================================
        private void SelectAllVisibleShelves()
        {
            for (int i = 0; i < _filteredMembers.Count; i++)
                _selectedBatchIds.Add(_filteredMembers[i].Unit.ReferenceId);
        }

        private void DrawStationarySelectedMenuButton(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            MsrGroupSnapshot grp,
            float thinRatio,
            string btnLabel,
            float fixedBtnW,
            int scopeCount,
            ref MsrTimedBanner feedback)
        {
            const string menuPopId = "##VeStorSelectedActionsPop";
            bool hasChecked = scopeCount > 0;

            Vector2 btnPos = ImGui.GetCursorScreenPos();
            if (!hasChecked) ImGui.BeginDisabled(true);
            if (MsrImGuiWidgets.Button(btnLabel, hasChecked ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneDark, minWidth: fixedBtnW) && hasChecked)
                ImGui.OpenPopup(menuPopId);
            if (!hasChecked) ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            {
                MsrImGuiWidgets.SetHoverHint(
                    hasChecked
                        ? $"{scopeCount} VDEV(s) selected — click for Move to zpool, Offline/Online, Hot spares, or Clear."
                        : "Select VDEV checkboxes below to move VDEVs, assign hot spares, or offline/online them in batch.",
                    MsrHintTone.Info, "SELECTED VDEVS");
            }

            ImGui.SetNextWindowPos(btnPos + new Vector2(fixedBtnW, MsrImGuiWidgets.FrameHeight + 4f), ImGuiCond.Appearing, new Vector2(1f, 0f));
            if (!ImGui.BeginPopup(menuPopId))
                return;

            if (scopeCount == 0)
            {
                ImGui.CloseCurrentPopup();
                ImGui.EndPopup();
                return;
            }

            int autoSpareEligible = 0;
            int clearSpareEligible = 0;
            int drainEligible = 0;
            int resumeEligible = 0;
            int emptyMovableCount = 0;
            int drainMoveEligibleCount = 0;
            float selectedUsableTb = 0f;
            float selectedWrittenTb = 0f;

            for (int i = 0; i < scopeCount; i++)
            {
                MsrUnitSnapshot u = _batchScopeMembers[i].Unit;
                CountHealthyBaysFromSnapshot(u);

                bool isFmt = u.ArrayRebuildingBayIndex == MsrStorageArrayState.VdevFormatInitIndex;
                float effU = u.ArrayUsableTb > 0.01f || u.ArrayHealth == MsrArrayHealth.Offline || isFmt ? u.ArrayUsableTb : u.Specs.StorageTb;
                selectedUsableTb += effU;
                selectedWrittenTb += u.ArrayLiveUsedTb;

                if (u.ArraySpareBayIndex >= 0)
                {
                    clearSpareEligible++;
                }
                else if (u.ArrayMode != MsrRaidMode.Jbod)
                {
                    MsrStorageArrayState liveArr = MsrHypervisorEngine.GetStorageArrayState(u.ReferenceId);
                    if (liveArr != null &&
                        MsrStoragePlacementMath.TryChooseAutoHotSpareBay(
                            liveArr, thinRatio, _bayTierScratch, _bayOccScratch, _bayHealthyScratch,
                            out _, out _, out _, out _))
                    {
                        autoSpareEligible++;
                    }
                }

                if (u.IsDraining || u.IsInMaintenance) resumeEligible++;
                else drainEligible++;

                if (!HasVdevHostedData(u))
                    emptyMovableCount++;
                else if (CanDrainVdevIntoOwnPool(u, out _, out _))
                    drainMoveEligibleCount++;
            }

            int totalMovableCount = emptyMovableCount + drainMoveEligibleCount;
            MsrImGuiWidgets.TextColored(
                MsrImGuiStyle.AccentCyan,
                $"{scopeCount} selected · {MsrHardwareSpecs.FormatStorageTb(selectedWrittenTb)} / {MsrHardwareSpecs.FormatStorageTb(selectedUsableTb)}");
            ImGui.Separator();

            // 1. Move to zpool submenu
            if (ImGui.BeginMenu(totalMovableCount > 0 ? $"Move to zpool ({totalMovableCount}/{scopeCount})##sel_mv" : "Move to zpool (blocked)##sel_mv", totalMovableCount > 0))
            {
                int emptyNotDefaultCnt = 0, drainNotDefaultCnt = 0, blockedNotDefaultCnt = 0;
                for (int i = 0; i < scopeCount; i++)
                {
                    MsrUnitSnapshot su = _batchScopeMembers[i].Unit;
                    if (MsrStorageArrayMath.IsDefaultPoolName(su.ArrayPoolName)) continue;
                    if (!HasVdevHostedData(su)) emptyNotDefaultCnt++;
                    else if (CanDrainVdevIntoOwnPool(su, out _, out _)) drainNotDefaultCnt++;
                    else blockedNotDefaultCnt++;
                }
                bool allDefault = (emptyNotDefaultCnt + drainNotDefaultCnt) == 0;
                string defItemLbl = allDefault
                    ? $"{MsrStorageArrayMath.DefaultPoolLabel} (already here)##bp_def"
                    : FormatBatchPoolMoveLabel(MsrStorageArrayMath.DefaultPoolLabel, emptyNotDefaultCnt, drainNotDefaultCnt, blockedNotDefaultCnt) + "##bp_def";
                if (allDefault) ImGui.BeginDisabled(true);
                if (ImGui.Selectable(defItemLbl, false) && !allDefault)
                {
                    CollectMovableOrDrainableBatchScopeRefIds(string.Empty);
                    MsrRaidMode defTopo = MsrHypervisorEngine.GetStoragePoolVdevMode(snap.ScopeId, grp.GroupName, string.Empty);
                    MsrStoragePoolOp op = drainNotDefaultCnt > 0 ? MsrStoragePoolOp.DrainAndMoveServersToPool : MsrStoragePoolOp.AssignServersToPool;
                    string msg = drainNotDefaultCnt > 0
                        ? $"Evacuating {drainNotDefaultCnt} VDEV(s), then attaching to {MsrStorageArrayMath.DefaultPoolLabel}."
                        : $"Attached {emptyNotDefaultCnt} empty VDEV(s) to {MsrStorageArrayMath.DefaultPoolLabel}.";
                    DispatchStoragePoolOp(ctx, snap, anchorRack, grp.GroupName, op, string.Empty, defTopo, _batchRefIdScratch, 0, msg, MsrImGuiStyle.AccentCyan, ref feedback);
                    ImGui.CloseCurrentPopup();
                }
                if (allDefault) ImGui.EndDisabled();

                for (int pi = 0; pi < _knownCustomPools.Count; pi++)
                {
                    string cPool = _knownCustomPools[pi];
                    int emptyNotInThisCnt = 0, drainNotInThisCnt = 0, blockedNotInThisCnt = 0;
                    for (int i = 0; i < scopeCount; i++)
                    {
                        MsrUnitSnapshot su = _batchScopeMembers[i].Unit;
                        if (string.Equals(MsrStorageArrayMath.SanitizePoolName(su.ArrayPoolName), cPool, StringComparison.OrdinalIgnoreCase)) continue;
                        if (!HasVdevHostedData(su)) emptyNotInThisCnt++;
                        else if (CanDrainVdevIntoOwnPool(su, out _, out _)) drainNotInThisCnt++;
                        else blockedNotInThisCnt++;
                    }
                    bool allInThis = (emptyNotInThisCnt + drainNotInThisCnt) == 0;
                    string pItemLbl = allInThis
                        ? $"{cPool} (already here)##bp_c_{pi}"
                        : FormatBatchPoolMoveLabel(cPool, emptyNotInThisCnt, drainNotInThisCnt, blockedNotInThisCnt) + $"##bp_c_{pi}";
                    if (allInThis) ImGui.BeginDisabled(true);
                    if (ImGui.Selectable(pItemLbl, false) && !allInThis)
                    {
                        CollectMovableOrDrainableBatchScopeRefIds(cPool);
                        MsrRaidMode pTopo = MsrHypervisorEngine.GetStoragePoolVdevMode(snap.ScopeId, grp.GroupName, cPool);
                        MsrStoragePoolOp op = drainNotInThisCnt > 0 ? MsrStoragePoolOp.DrainAndMoveServersToPool : MsrStoragePoolOp.AssignServersToPool;
                        string msg = drainNotInThisCnt > 0
                            ? $"Evacuating {drainNotInThisCnt} VDEV(s), then attaching to '{cPool}'."
                            : $"Attached {emptyNotInThisCnt} empty VDEV(s) to zpool '{cPool}'.";
                        DispatchStoragePoolOp(ctx, snap, anchorRack, grp.GroupName, op, cPool, pTopo, _batchRefIdScratch, 0, msg, MsrImGuiStyle.AccentCyan, ref feedback);
                        ImGui.CloseCurrentPopup();
                    }
                    if (allInThis) ImGui.EndDisabled();
                }

                ImGui.Separator();
                if (ImGui.Selectable($"+ New zpool from {totalMovableCount} VDEV{(totalMovableCount == 1 ? "" : "s")}...##bp_new", false))
                {
                    OpenCreateZpoolModal(ctx, snap, grp, _selectedBatchIds);
                    ImGui.CloseCurrentPopup();
                }
                ImGui.EndMenu();
            }

            // 2. Hot spares submenu
            bool canEditSpares = autoSpareEligible > 0 || clearSpareEligible > 0;
            if (ImGui.BeginMenu("Hot spares##sel_sp", canEditSpares))
            {
                if (autoSpareEligible == 0) ImGui.BeginDisabled(true);
                if (ImGui.Selectable($"Assign Auto Hot Spare ({autoSpareEligible} eligible)##bsp_auto", false) && autoSpareEligible > 0)
                {
                    CollectBatchScopeRefIds();
                    DispatchBatchStorageOp(ctx, anchorRack, MsrBatchStorageOp.AutoAssignHotSpare, 0, _batchRefIdScratch,
                        $"Assigned standby Hot Spare on {autoSpareEligible} VDEV(s).", MsrImGuiStyle.AccentCyan, ref feedback);
                    ImGui.CloseCurrentPopup();
                }
                if (autoSpareEligible == 0) ImGui.EndDisabled();

                if (clearSpareEligible == 0) ImGui.BeginDisabled(true);
                if (ImGui.Selectable($"Release Hot Spares to pool ({clearSpareEligible} active)##bsp_rel", false) && clearSpareEligible > 0)
                {
                    CollectBatchScopeRefIds();
                    DispatchBatchStorageOp(ctx, anchorRack, MsrBatchStorageOp.ClearHotSpares, 0, _batchRefIdScratch,
                        $"Released standby Hot Spares on {clearSpareEligible} VDEV(s).", MsrImGuiStyle.AccentCyan, ref feedback);
                    ImGui.CloseCurrentPopup();
                }
                if (clearSpareEligible == 0) ImGui.EndDisabled();
                ImGui.EndMenu();
            }

            // 3. Offline (Drain -> Maint) / Online
            if (drainEligible > 0)
            {
                if (ImGui.Selectable($"Offline ({drainEligible} VDEV{(drainEligible == 1 ? "" : "s")})##sel_drn", false))
                {
                    CollectBatchScopeRefIds();
                    DispatchBatchStorageOp(ctx, anchorRack, MsrBatchStorageOp.SetMaintenance, 1, _batchRefIdScratch,
                        $"Draining {drainEligible} VDEV(s) for offline maintenance.", MsrImGuiStyle.AccentCyan, ref feedback);
                    ImGui.CloseCurrentPopup();
                }
                if (ImGui.IsItemHovered())
                {
                    _currHoveredBatchDrain = true;
                    MsrImGuiWidgets.SetHoverHint(
                        $"Evacuate ZVOL extents from {drainEligible} VDEV(s) onto siblings and offline for maintenance. The zpool Capacity bar previews post-drain fill.",
                        MsrHintTone.Info, "ZPOOL OFFLINE");
                }
            }
            if (resumeEligible > 0)
            {
                if (ImGui.Selectable($"Online ({resumeEligible} VDEV{(resumeEligible == 1 ? "" : "s")})##sel_res", false))
                {
                    CollectBatchScopeRefIds();
                    DispatchBatchStorageOp(ctx, anchorRack, MsrBatchStorageOp.SetMaintenance, 0, _batchRefIdScratch,
                        $"Brought {resumeEligible} VDEV(s) back online.", MsrImGuiStyle.StatusOk, ref feedback);
                    ImGui.CloseCurrentPopup();
                }
            }

            ImGui.Separator();
            if (scopeCount < _filteredMembers.Count && ImGui.Selectable($"Select all visible ({_filteredMembers.Count})##sel_all", false))
                SelectAllVisibleShelves();
            if (ImGui.Selectable("Clear selection##sel_clr", false))
            {
                _selectedBatchIds.Clear();
                ImGui.CloseCurrentPopup();
            }

            ImGui.EndPopup();
        }

        // =====================================================================
        // OPENZFS ZPOOL CARDS (Cohesive Bracket + Topology Popover + Inline Drawer)
        // =====================================================================
        private bool DrawByZpoolGroups(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            MsrGroupSnapshot grp,
            float thin,
            ref MsrTimedBanner feedback)
        {
            bool drewDrawer = false;
            ImDrawListPtr dl = ImGui.GetWindowDrawList();

            bool drewBackupSectionDivider = false;
            int backupTargetCount = 0;
            for (int bi = 0; bi < _poolBuckets.Count; bi++)
                if (_poolBuckets[bi].IsReplicaTarget) backupTargetCount++;

            for (int b = 0; b < _poolBuckets.Count; b++)
            {
                PoolBucket bucket = _poolBuckets[b];
                if (bucket.IsReplicaTarget && !drewBackupSectionDivider && b > 0 && backupTargetCount > 0)
                {
                    drewBackupSectionDivider = true;
                    ImGui.Spacing();
                    MsrImGuiWidgets.TextColored(
                        MsrImGuiStyle.AccentViolet,
                        $"BACKUP TARGET ZPOOLS ({backupTargetCount})  ·  Receiving asynchronous ZFS snapshots");
                    ImGui.Spacing();
                }

                string poolKey = bucket.PoolKey;
                bool isCollapsed = _collapsedPoolKeys.Contains(poolKey);

                Vector4 poolAccent = DrawZpoolHeaderCard(ctx, snap, anchorRack, grp, bucket, b, thin, ref isCollapsed, ref feedback);

                if (isCollapsed) _collapsedPoolKeys.Add(poolKey);
                else _collapsedPoolKeys.Remove(poolKey);

                if (!isCollapsed)
                {
                    // Visual bracket rail connecting this zpool's VDEV table, inline 8-Bay Drawer, and ZVOL table!
                    Vector2 bodyStart = ImGui.GetCursorScreenPos();
                    float railX = bodyStart.x + 2.5f;
                    ImGui.Indent(10f);

                    if (bucket.Members.Count == 0)
                    {
                        ImGui.Spacing();
                        MsrKit.Callout(
                            $"##EmptyPoolCallout_{b}",
                            MsrTone.Info,
                            $"zpool '{bucket.DisplayName}' has 0 enrolled VDEVs",
                            "Select 2U VDEVs in another pool and choose 'Move to zpool...', or switch to 'By Rack' and click 'Pool Rack' to group an entire rack.");
                    }
                    else
                    {
                        DrawVdevShelvesTable(
                            ctx, anchorRack, grp, thin, bucket.Members,
                            $"pool_{b}", hideRackInLabel: false, showPoolTag: false, ref feedback);

                        // Render Selected 2U VDEV Shelf 8-Bay NVMe Drawer inline right beneath its owning zpool!
                        if (_selectedStorageRefId != 0L)
                        {
                            MsrGroupMemberSnapshot selInPool = null;
                            for (int mi = 0; mi < bucket.AllPoolMembers.Count; mi++)
                            {
                                if (bucket.AllPoolMembers[mi].Unit.ReferenceId == _selectedStorageRefId)
                                {
                                    selInPool = bucket.AllPoolMembers[mi];
                                    break;
                                }
                            }
                            if (selInPool != null)
                            {
                                ImGui.Spacing();
                                if (_scrollToDrawerPending)
                                {
                                    ImGui.SetScrollHereY(0.25f);
                                    _scrollToDrawerPending = false;
                                }
                                DrawVdevShelfDrawer(ctx, snap, anchorRack, grp, selInPool, thin, ref feedback);
                                drewDrawer = true;
                            }
                        }

                        if (bucket.IncomingReplicaSources.Count > 0)
                        {
                            DrawPoolIncomingReplicasSection(ctx, snap, anchorRack, grp, bucket, b, ref feedback);
                        }

                        if (bucket.Zvols.Count > 0)
                        {
                            DrawPoolZvolsSection(ctx, snap, anchorRack, grp, bucket, b, ref feedback);
                        }
                        else if (bucket.TotalMemberCount > 0 && bucket.IncomingReplicaSources.Count == 0)
                        {
                            ImGui.Spacing();
                            string emptyZvolNote = bucket.HasInitializingVdev
                                ? "No ZVOLs yet: VDEV geometry is still initializing."
                                : "No ZVOL datasets allocated in this zpool.";
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, emptyZvolNote);
                        }
                    }

                    ImGui.Unindent(10f);
                    Vector2 bodyEnd = ImGui.GetCursorScreenPos();
                    if (bodyEnd.y > bodyStart.y + 4f)
                    {
                        dl.AddLine(
                            new Vector2(railX, bodyStart.y - 2f),
                            new Vector2(railX, bodyEnd.y - 2f),
                            MsrImGuiStyle.WithAlpha(poolAccent, 0.45f),
                            2.5f);
                    }
                    ImGui.Spacing();
                    ImGui.Spacing();
                }
            }
            return drewDrawer;
        }

        private Vector4 DrawZpoolHeaderCard(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            MsrGroupSnapshot grp,
            PoolBucket bucket,
            int poolIdx,
            float thin,
            ref bool isCollapsed,
            ref MsrTimedBanner feedback)
        {
            float effThin = thin > 0.1f ? thin : 1.0f;
            float totalPhysUsedTb = bucket.LiveTb; // LiveTb already includes ReplicaReservedTb
            float physFrac = bucket.UsableTb > 0.01f ? (totalPhysUsedTb / bucket.UsableTb) : 0f;
            float resPhysFrac = bucket.UsableTb > 0.01f ? (bucket.ReservedTb / bucket.UsableTb) : 0f;
            bool overReserved = bucket.UsableTb > 0.01f && bucket.ReservedTb > bucket.UsableTb * effThin + 0.1f;
            bool highCow = physFrac >= MsrStorageArrayMath.ZfsCowOptimalCeilingFrac;
            bool critCow = bucket.HasFullVdev || physFrac >= MsrStorageArrayMath.ZfsCowWarnCeilingFrac || (bucket.UsableTb > 0.01f && physFrac >= 0.995f);

            // Compute projected post-drain fill if hovering Drain on a VDEV OR hovering this pool as a Drain destination!
            float projDrainPhysFrac = -1f;
            bool drainWouldOverflow = false;
            bool isIncomingPoolDrainPreview = false;
            float remActiveUsableTb = bucket.ActiveOnlyUsableTb;
            float previewLiveTb = bucket.LiveTb;
            if (_prevHoveredDrainDstPoolKey != null &&
                string.Equals(_prevHoveredDrainDstPoolKey, bucket.PoolKey, StringComparison.OrdinalIgnoreCase) &&
                _prevHoveredDrainAddLiveTb > 0.01f)
            {
                isIncomingPoolDrainPreview = true;
                previewLiveTb = bucket.LiveTb + _prevHoveredDrainAddLiveTb;
                if (bucket.ActiveOnlyUsableTb <= 0.05f || previewLiveTb > bucket.ActiveOnlyUsableTb * 0.985f)
                {
                    projDrainPhysFrac = 1.0f;
                    drainWouldOverflow = true;
                }
                else
                {
                    projDrainPhysFrac = Mathf.Clamp(previewLiveTb / bucket.ActiveOnlyUsableTb, physFrac, 1.0f);
                }
            }
            else
            {
                ComputeHoveredDrainProjection(bucket, out remActiveUsableTb, out bool anyDrainTargetInPool);
                if (anyDrainTargetInPool && bucket.LiveTb > 0.05f)
                {
                    if (remActiveUsableTb <= 0.05f || bucket.LiveTb > remActiveUsableTb * 0.98f)
                    {
                        projDrainPhysFrac = 1.0f;
                        drainWouldOverflow = true;
                    }
                    else
                    {
                        projDrainPhysFrac = Mathf.Clamp(bucket.LiveTb / remActiveUsableTb, physFrac, 1.0f);
                    }
                }
            }

            string topoShort = MsrStorageArrayMath.FormatRaidModeShort(bucket.VdevMode);
            string badgeTxt;
            string badgeShort = null; // used when the header row is tight; the activity gauge names the target pool
            Vector4 accentCol;
            if (bucket.HasOfflineVdev)
            {
                badgeTxt = "FAULTED";
                accentCol = MsrImGuiStyle.StatusErr;
            }
            else if (drainWouldOverflow)
            {
                badgeTxt = "OVER CAPACITY";
                accentCol = MsrImGuiStyle.StatusErr;
            }
            else if (bucket.HasInitializingVdev)
            {
                float initPct = bucket.InitVdevCount > 0 ? (bucket.InitProgressSum / bucket.InitVdevCount) * 100f : 0f;
                badgeTxt = $"INIT {initPct:F0}%";
                accentCol = MsrImGuiStyle.AccentCyan;
            }
            else if (bucket.MovingZvolCount > 0 && !string.IsNullOrEmpty(bucket.DrainingToPoolDisplay))
            {
                float movPct = (bucket.MovingProgressSum / bucket.MovingZvolCount) * 100f;
                badgeTxt = $"SENDING TO {bucket.DrainingToPoolDisplay} {movPct:F0}%";
                badgeShort = $"SENDING {movPct:F0}%";
                accentCol = MsrImGuiStyle.AccentCyan;
            }
            else if (bucket.HasDegradedVdev)
            {
                badgeTxt = "DEGRADED";
                accentCol = critCow ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn;
            }
            else if (bucket.HasResilveringVdev)
            {
                badgeTxt = "RESILVERING";
                accentCol = MsrImGuiStyle.AccentCyan;
            }
            else if (bucket.HealingHaCopyCount > 0)
            {
                badgeTxt = "HEALING";
                accentCol = MsrImGuiStyle.AccentCyan;
            }
            else if (bucket.HasFailedDrive)
            {
                badgeTxt = "SSD FAULT";
                accentCol = critCow ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn;
            }
            else if (bucket.HasFullVdev)
            {
                badgeTxt = "FULL";
                accentCol = MsrImGuiStyle.StatusErr;
            }
            else if (critCow)
            {
                badgeTxt = physFrac >= 0.995f ? "FULL" : "CRITICAL";
                accentCol = MsrImGuiStyle.StatusErr;
            }
            else if (highCow)
            {
                badgeTxt = "COW >80%";
                accentCol = MsrImGuiStyle.StatusWarn;
            }
            else if (overReserved)
            {
                badgeTxt = "OVER-QUOTA";
                accentCol = MsrImGuiStyle.StatusWarn;
            }
            else if (bucket.TotalMemberCount == 0)
            {
                badgeTxt = "EMPTY";
                accentCol = MsrImGuiStyle.TextMuted;
            }
            else if (bucket.OnlineActiveCount == 0 && bucket.MaintCount > 0)
            {
                badgeTxt = "MAINT";
                accentCol = MsrImGuiStyle.StatusWarn;
            }
            else if (bucket.TotalSsdCount == 0)
            {
                badgeTxt = "NO DISKS";
                accentCol = MsrImGuiStyle.StatusWarn;
            }
            else if (bucket.VdevMode == MsrRaidMode.Jbod)
            {
                badgeTxt = "NO PARITY";
                accentCol = MsrImGuiStyle.StatusWarn;
            }
            else if (bucket.HasUnderWidthVdev)
            {
                badgeTxt = "UNDER-WIDTH";
                accentCol = MsrImGuiStyle.StatusWarn;
            }
            else
            {
                badgeTxt = bucket.IsReplicaTarget ? "ZFS RECV" : "ONLINE";
                accentCol = bucket.IsReplicaTarget ? MsrImGuiStyle.AccentViolet : MsrImGuiStyle.StatusOk;
            }

            bool localCollapsed = isCollapsed;
            MsrTimedBanner localFeedback = feedback;
            long jumpToVdevId = 0L;

            MsrImGuiWidgets.FramedCard(
                $"VeZpoolCard_{grp.GroupName}_{poolIdx}",
                MsrImGuiStyle.CardBg,
                (critCow || bucket.HasOfflineVdev || drainWouldOverflow) ? MsrImGuiStyle.StatusErr
                    : isIncomingPoolDrainPreview ? MsrImGuiStyle.AccentCyan
                    : MsrImGuiStyle.BorderSubtle,
                accentCol,
                3.5f,
                padR =>
                {
                    float availW = Mathf.Max(200f, ImGui.GetContentRegionAvail().x - padR);
                    bool canMoveOut = _poolBuckets.Count > 1 && bucket.Zvols.Count > 0 && !bucket.HasOfflineVdev;
                    float movableLiveTb = bucket.MovableLiveTb;
                    string drainPopId = $"##zp_drain_pop_{poolIdx}";
                    string morePopId = $"##zp_more_pop_{poolIdx}";

                    // Fixed right-side buttons: [Replicate... / Replica / Replicas (N)] (when FW T2 unlocked) [Move data...] [...]
                    bool replUnlocked = MsrResearchEngine.IsUnlocked(MsrResearchNodeId.ZfsReplicationT2);
                    bool anyIncomingFailover = false;
                    for (int ri = 0; ri < bucket.IncomingReplicaSources.Count; ri++)
                    {
                        if (bucket.IncomingReplicaSources[ri].HasAwaitingReplicaFailover || bucket.IncomingReplicaSources[ri].HasOfflineVdev)
                        {
                            anyIncomingFailover = true;
                            break;
                        }
                    }
                    string replBtnLabel = bucket.IsReplicaTarget
                        ? $"ZFS Recv ({bucket.IncomingReplicaSources.Count})"
                        : (!string.IsNullOrEmpty(bucket.ReplicaTargetStored) ? "ZFS Send..." : "Replicate...");
                    float replBtnW = (!ctx.ViewOnly && replUnlocked) ? (MsrImGuiWidgets.MeasureButtonWidth(replBtnLabel) + 6f) : 0f;
                    float rightBtnsW = ctx.ViewOnly
                        ? 0f
                        : replBtnW + MsrImGuiWidgets.MeasureButtonWidth(MoveDataLabel) + 6f + MsrImGuiWidgets.MeasureButtonWidth("...");

                    // Fixed-slot Host Protection badge (Stage 1 / Stage 2 Replication / Stage 3 HA RF=2/RF=3)
                    ResolvePoolProtectionBadge(bucket, out string protBadge, out Vector4 protCol, out string protHint);
                    float protBadgeW = !string.IsNullOrEmpty(protBadge) ? (MsrKit.MeasureTag(protBadge) + 6f) : 0f;

                    // Fit the row from real widths. The buttons drop to their own line based only on the pool name and
                    // VDEV count, so a changing status never makes them jump; the status and meta text give way instead.
                    string toggleLbl = $"{(localCollapsed ? ">" : "v")} {bucket.DisplayName}##zp_tog_{poolIdx}";
                    string metaTxt = $"{topoShort} · {bucket.TotalMemberCount} VDEV{(bucket.TotalMemberCount == 1 ? "" : "s")} · {bucket.Zvols.Count} ZVOL{(bucket.Zvols.Count == 1 ? "" : "s")}";
                    bool showChiclets = bucket.AllPoolMembers.Count > 1;
                    float leftFixedW = MsrNav.MeasureGhostButton(toggleLbl) + 4f +
                                       protBadgeW +
                                       (showChiclets ? 10f + MeasurePoolVdevChiclets(bucket) : 0f);
                    float btnsReserveW = rightBtnsW > 0f ? rightBtnsW + ImGui.GetStyle().ItemSpacing.x + 8f : 0f;
                    bool btnsOnOwnRow = rightBtnsW > 0f &&
                                        availW - leftFixedW - btnsReserveW < MsrKit.MeasureStatusPill("OVER CAPACITY");
                    float pillBudget = availW - leftFixedW - (btnsOnOwnRow ? 0f : btnsReserveW);
                    string pillShown = badgeTxt;
                    if (badgeShort != null && MsrKit.MeasureStatusPill(badgeTxt) > pillBudget)
                        pillShown = badgeShort;
                    float metaBudget = pillBudget - MsrKit.MeasureStatusPill(pillShown) - 14f;
                    string metaShown = ImGui.CalcTextSize(metaTxt).x <= metaBudget ? metaTxt
                                     : ImGui.CalcTextSize(topoShort).x <= metaBudget ? topoShort
                                     : null;

                    // Left side: collapse toggle with the pool name, status, one mini-tank per shelf, layout and counts
                    if (MsrNav.GhostButton(toggleLbl))
                        localCollapsed = !localCollapsed;
                    if (ImGui.IsItemHovered())
                    {
                        MsrImGuiWidgets.SetHoverHint(
                            $"{metaTxt} · {bucket.TotalSsdCount} SSDs — click to {(localCollapsed ? "expand" : "collapse")} '{bucket.DisplayName}'.",
                            MsrHintTone.Info, "ZPOOL");
                    }

                    ImGui.SameLine(0f, 4f);
                    MsrKit.CellAlignToFrame(MsrKit.PillHeight);
                    MsrKit.StatusPill(pillShown, accentCol);

                    if (!string.IsNullOrEmpty(protBadge))
                    {
                        ImGui.SameLine(0f, 6f);
                        MsrKit.CellAlignToFrame(MsrKit.PillHeight);
                        MsrKit.Tag(protBadge, protCol, protHint);
                    }

                    if (showChiclets)
                    {
                        ImGui.SameLine(0f, 10f);
                        long clickedVdev = DrawPoolVdevChiclets(bucket);
                        if (clickedVdev != 0L)
                            jumpToVdevId = clickedVdev;
                    }

                    if (metaShown != null)
                    {
                        ImGui.SameLine(0f, 10f);
                        MsrKit.CellAlignText();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, metaShown);
                    }

                    // Right side: [Move data...] [...]
                    if (!ctx.ViewOnly)
                    {
                        if (!btnsOnOwnRow)
                        {
                            ImGui.SameLine();
                            MsrImGuiWidgets.AlignRight(rightBtnsW + padR, minGap: 8f);
                        }
                        else
                        {
                            ImGui.Spacing();
                        }
                        Vector2 popupPos = ImGui.GetCursorScreenPos() + new Vector2(rightBtnsW, MsrImGuiWidgets.FrameHeight + 4f);

                        // Opened from the "..." menu, the problem line, or UiPreview ("layout") -> launches centered IMsrPopupWindow modal
                        if (_pendingOpenTopoPoolIdx == poolIdx)
                        {
                            _pendingOpenTopoPoolIdx = -1;
                            OpenZpoolTopologyModal(ctx, snap, grp, bucket, poolIdx);
                        }
                        if (_pendingOpenReplPoolIdx == poolIdx)
                        {
                            _pendingOpenReplPoolIdx = -1;
                            ctx.ZpoolReplicationPopup.Open(snap, grp.GroupName, bucket.PoolKey, (msg, col) =>
                            {
                                _pendingCreatedToast = msg;
                                _pendingToastCol = col;
                            });
                        }

                        // 0. Role-aware Replication button (when FW T2 ZFS Replication is unlocked)
                        if (replUnlocked)
                        {
                            MsrButtonTone repTone = anyIncomingFailover ? MsrImGuiStyle.ToneOrange
                                                  : !string.IsNullOrEmpty(bucket.ReplicaTargetStored) ? MsrImGuiStyle.TonePrimary
                                                  : MsrImGuiStyle.ToneDark;
                            if (MsrImGuiWidgets.Button($"{replBtnLabel}##zprep_{poolIdx}", repTone))
                                _pendingOpenReplPoolIdx = poolIdx;
                            if (ImGui.IsItemHovered())
                            {
                                string repTip = bucket.IsReplicaTarget
                                    ? $"Backup target receiving {bucket.IncomingReplicaSources.Count} ZFS replication stream(s) ({MsrHardwareSpecs.FormatStorageTb(bucket.ReplicaReservedTb)} reserved). Click to view streams or Failover."
                                    : $"Configure ZFS Snapshots, RPO schedule, Auto-Failover, or execute Failover / LAN Restore for '{bucket.DisplayName}'.";
                                MsrImGuiWidgets.SetHoverHint(repTip, MsrHintTone.Info, "REPLICATE");
                            }
                            ImGui.SameLine(0f, 6f);
                        }

                        // 1. Move data to another zpool (fixed slot, disabled while there is nothing to move or nowhere to go)
                        if (!canMoveOut) ImGui.BeginDisabled(true);
                        if (MsrImGuiWidgets.Button($"{MoveDataLabel}##zpdrn_{poolIdx}", MsrImGuiStyle.ToneDark) && canMoveOut)
                            ImGui.OpenPopup(drainPopId);
                        if (!canMoveOut) ImGui.EndDisabled();
                        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                        {
                            MsrImGuiWidgets.SetHoverHint(
                                canMoveOut
                                    ? $"Live zfs send/recv of all {Math.Max(1, bucket.Zvols.Count)} ZVOL(s) ({MsrHardwareSpecs.FormatStorageTb(movableLiveTb)} written) from '{bucket.DisplayName}' to another zpool (0 downtime)."
                                    : _poolBuckets.Count <= 1
                                        ? "Create a 2nd zpool (+ New zpool) to migrate ZVOLs into."
                                        : bucket.HasOfflineVdev
                                            ? $"'{bucket.DisplayName}' has a faulted VDEV — restore it or failover to replica first."
                                            : bucket.IsReplicaTarget && bucket.Zvols.Count == 0
                                                ? $"'{bucket.DisplayName}' only holds replicated snapshots (no live ZVOLs to migrate)."
                                                : $"'{bucket.DisplayName}' holds no ZVOL datasets.",
                                MsrHintTone.Info, "ZFS SEND/RECV");
                        }

                        if (_pendingOpenDrainPoolIdx == poolIdx)
                        {
                            _pendingOpenDrainPoolIdx = -1;
                            if (canMoveOut)
                                ImGui.OpenPopup(drainPopId);
                        }
                        ImGui.SetNextWindowPos(popupPos, ImGuiCond.Appearing, new Vector2(1f, 0f));

                        if (ImGui.BeginPopup(drainPopId))
                        {
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, $"Migrate ZVOLs from '{bucket.DisplayName}' to:");
                            MsrImGuiWidgets.TextColored(
                                MsrImGuiStyle.TextMuted,
                                $"Live zfs send | zfs recv of {Math.Max(1, bucket.Zvols.Count)} ZVOL(s) ({MsrHardwareSpecs.FormatStorageTb(movableLiveTb)} written) · 0 downtime");
                            ImGui.Separator();
                            ImGui.Spacing();

                            for (int di = 0; di < _poolBuckets.Count; di++)
                            {
                                PoolBucket dst = _poolBuckets[di];
                                if (string.Equals(dst.PoolKey, bucket.PoolKey, StringComparison.OrdinalIgnoreCase))
                                    continue;

                                float dstFreePhys = Mathf.Max(0f, dst.ActiveOnlyUsableTb - dst.LiveTb);
                                float postFill = dst.ActiveOnlyUsableTb > 0.01f
                                    ? ((dst.LiveTb + movableLiveTb) / dst.ActiveOnlyUsableTb)
                                    : (movableLiveTb > 0.01f ? 2f : 0f);
                                bool dstHasVdevs = dst.OnlineActivePopulatedCount > 0;
                                bool fits = PoolFits(dst, movableLiveTb);
                                string dstTopo = MsrStorageArrayMath.FormatRaidModeShort(dst.VdevMode);
                                string statusTag = !dstHasVdevs
                                    ? (dst.HasInitializingVdev ? "Initializing VDEVs..." : "No active VDEVs")
                                    : !fits
                                        ? $"Only {MsrHardwareSpecs.FormatStorageTb(dstFreePhys)} free"
                                        : postFill >= MsrStorageArrayMath.ZfsCowOptimalCeilingFrac
                                            ? $"{postFill * 100f:F0}% full after, low space"
                                            : $"{postFill * 100f:F0}% full after";

                                string itemLbl = $"{dst.DisplayName}  ({dstTopo} · {dst.OnlineActivePopulatedCount} VDEV{(dst.OnlineActivePopulatedCount == 1 ? "" : "s")})   [{statusTag}]##zpdrn_dst_{di}";
                                if (!fits) ImGui.BeginDisabled(true);
                                if (ImGui.Selectable(itemLbl, false) && fits)
                                {
                                    DispatchStoragePoolOp(
                                        ctx, snap, anchorRack, grp.GroupName,
                                        MsrStoragePoolOp.DrainPoolToPool,
                                        bucket.PoolKey,
                                        dst.VdevMode,
                                        null,
                                        0,
                                        $"Migrating ZVOLs '{bucket.DisplayName}' -> '{dst.DisplayName}' ({Math.Max(1, bucket.Zvols.Count)} ZVOLs · {MsrHardwareSpecs.FormatStorageTb(movableLiveTb)}).",
                                        MsrImGuiStyle.AccentCyan,
                                        ref localFeedback,
                                        destPoolName: dst.PoolKey);
                                    ImGui.CloseCurrentPopup();
                                }
                                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                                {
                                    _currHoveredDrainDstPoolKey = dst.PoolKey;
                                    _currHoveredDrainAddLiveTb = movableLiveTb;
                                }
                                if (!fits) ImGui.EndDisabled();
                            }

                            ImGui.EndPopup();
                        }

                        // 2. Everything rarer: rebalance, layout, select, spares, dissolve
                        ImGui.SameLine(0f, 6f);
                        if (MsrImGuiWidgets.Button($"...##zpmore_{poolIdx}", MsrImGuiStyle.ToneDark))
                            ImGui.OpenPopup(morePopId);
                        if (ImGui.IsItemHovered())
                            MsrImGuiWidgets.SetHoverHint($"Pool actions for '{bucket.DisplayName}': rebalance, VDEV topology, select VDEVs, hot spares, dissolve.", MsrHintTone.Info, "ZPOOL");

                        if (_pendingOpenMorePoolIdx == poolIdx)
                        {
                            _pendingOpenMorePoolIdx = -1;
                            ImGui.OpenPopup(morePopId);
                        }
                        ImGui.SetNextWindowPos(popupPos, ImGuiCond.Appearing, new Vector2(1f, 0f));
                        if (ImGui.BeginPopup(morePopId))
                        {
                            bool canRebalance = bucket.OnlineActivePopulatedCount >= 2;
                            if (PoolMenuItem("Rebalance stripes##zpm_reb", canRebalance,
                                    canRebalance
                                        ? $"Rebalance ZVOL stripes evenly across all {bucket.OnlineActivePopulatedCount} active VDEVs in '{bucket.DisplayName}' (0 ms VM lag)."
                                        : $"Needs at least 2 active VDEVs with SSDs in '{bucket.DisplayName}'.",
                                    "REBALANCE"))
                            {
                                DispatchStoragePoolOp(
                                    ctx, snap, anchorRack, grp.GroupName,
                                    MsrStoragePoolOp.RebalancePoolNow,
                                    bucket.PoolKey,
                                    bucket.VdevMode,
                                    null,
                                    0,
                                    $"Triggered OpenZFS stripe rebalance across {bucket.OnlineActivePopulatedCount} VDEVs in '{bucket.DisplayName}'.",
                                    MsrImGuiStyle.AccentCyan,
                                    ref localFeedback);
                            }
                            if (PoolMenuItem($"VDEV topology / HA: {topoShort}...##zpm_topo", true,
                                    bucket.HasAnyHostedData
                                        ? "Inspect VDEV topology & HA modes. Locked while the zpool hosts ZVOLs — migrate ZVOLs out first to reformat."
                                        : "Empty zpool: change VDEV topology or Host Redundancy (Single-Host / HA RF=2 / RF=3).",
                                    "VDEV TOPOLOGY"))
                            {
                                _pendingOpenTopoPoolIdx = poolIdx;
                            }
                            if (PoolMenuItem(replUnlocked ? "Replicate... (ZFS Snapshots)##zpm_rep" : "Replicate... (FW T2 Locked)##zpm_rep", true,
                                    replUnlocked
                                        ? $"Configure Primary -> Replica ZFS snapshots, Auto-Failover, or Failover/Restore for '{bucket.DisplayName}'."
                                        : "Research 'ZFS Snapshots & Async Replication' (FW T2) in your R&D Lab to unlock.",
                                    "REPLICATE"))
                            {
                                _pendingOpenReplPoolIdx = poolIdx;
                            }
                            ImGui.Separator();
                            if (bucket.Members.Count > 0)
                            {
                                bool allPoolSelected = true;
                                for (int mi = 0; mi < bucket.Members.Count; mi++)
                                {
                                    if (!_selectedBatchIds.Contains(bucket.Members[mi].Unit.ReferenceId))
                                    {
                                        allPoolSelected = false;
                                        break;
                                    }
                                }
                                string poolSelLbl = allPoolSelected
                                    ? $"Deselect all {bucket.Members.Count} VDEV(s) in '{bucket.DisplayName}'##zpm_sel"
                                    : $"Select all {bucket.Members.Count} VDEV(s) in '{bucket.DisplayName}'##zpm_sel";
                                if (ImGui.Selectable(poolSelLbl))
                                {
                                    for (int mi = 0; mi < bucket.Members.Count; mi++)
                                    {
                                        if (allPoolSelected)
                                            _selectedBatchIds.Remove(bucket.Members[mi].Unit.ReferenceId);
                                        else
                                            _selectedBatchIds.Add(bucket.Members[mi].Unit.ReferenceId);
                                    }
                                }
                                if (bucket.VdevMode != MsrRaidMode.Jbod &&
                                    ImGui.Selectable($"Auto-Assign Hot Spares in '{bucket.DisplayName}'##zpm_sp"))
                                {
                                    _batchRefIdScratch.Clear();
                                    for (int mi = 0; mi < bucket.AllPoolMembers.Count; mi++)
                                        _batchRefIdScratch.Add(bucket.AllPoolMembers[mi].Unit.ReferenceId);
                                    DispatchBatchStorageOp(
                                        ctx, anchorRack, MsrBatchStorageOp.AutoAssignHotSpare, 0, _batchRefIdScratch,
                                        $"Auto-assigned standby Hot Spares across '{bucket.DisplayName}'.",
                                        MsrImGuiStyle.AccentCyan, ref localFeedback);
                                }
                            }
                            if (!bucket.IsDefaultPool)
                            {
                                if (bucket.Members.Count > 0) ImGui.Separator();
                                bool holdsBackups = bucket.IsReplicaTarget || bucket.IncomingReplicaSources.Count > 0;
                                bool canDissolve = !bucket.HasAnyHostedData && !holdsBackups;
                                if (!canDissolve) ImGui.BeginDisabled(true);
                                ImGui.PushStyleColor(ImGuiCol.Text, MsrImGuiStyle.StatusErr);
                                if (ImGui.Selectable($"Dissolve '{bucket.DisplayName}' -> {MsrStorageArrayMath.DefaultPoolLabel}##zpm_dis") && canDissolve)
                                {
                                    DispatchStoragePoolOp(
                                        ctx, snap, anchorRack, grp.GroupName,
                                        MsrStoragePoolOp.DeletePool,
                                        bucket.PoolKey,
                                        bucket.VdevMode,
                                        null,
                                        0,
                                        $"Dissolved zpool '{bucket.DisplayName}' — empty VDEVs returned to {MsrStorageArrayMath.DefaultPoolLabel}.",
                                        MsrImGuiStyle.AccentCyan,
                                        ref localFeedback);
                                }
                                ImGui.PopStyleColor();
                                if (!canDissolve)
                                {
                                    ImGui.EndDisabled();
                                    if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                                        MsrImGuiWidgets.SetHoverHint(
                                            holdsBackups
                                                ? $"Locked: '{bucket.DisplayName}' is a ZFS Recv target for other zpools. Disable incoming replication first."
                                                : $"Locked: '{bucket.DisplayName}' still hosts ZVOL datasets — use 'Migrate ZVOLs...' first, then dissolve.",
                                            MsrHintTone.Warn, "DISSOLVE");
                                }
                            }
                            ImGui.EndPopup();
                        }
                    }

                    // Row 2: Always 3 uniform bars on every populated pool (Capacity | I/O | Replica / Activity / Protection).
                    // Same 3-column rhythm on every pool card — zero jumping when tasks start/stop, and replaces the old wide Replica box!
                    if (bucket.TotalMemberCount > 0)
                    {
                        ImGui.Spacing();
                        float fullBarRowW = Mathf.Max(260f, ImGui.GetContentRegionAvail().x - padR);
                        float gapW = 16f;
                        float usableW = Mathf.Max(180f, fullBarRowW - gapW * 2f);
                        float capBarW = Mathf.Floor(usableW * 0.34f);
                        float ioBarW = Mathf.Floor(usableW * 0.30f);
                        float thirdBarW = Mathf.Max(90f, usableW - capBarW - ioBarW);

                        Vector2 rowOrigin = ImGui.GetCursorScreenPos();

                        string capRight;
                        bool snapDominated = bucket.ReplicaReservedTb > 0.01f && (totalPhysUsedTb - bucket.ReplicaReservedTb) < 0.05f;
                        if (projDrainPhysFrac < 0f)
                        {
                            capRight = snapDominated
                                ? $"{MsrHardwareSpecs.FormatStorageTb(bucket.ReplicaReservedTb)} / {MsrHardwareSpecs.FormatStorageTb(bucket.UsableTb)} ({physFrac * 100f:F0}%)"
                                : bucket.ReplicaReservedTb > 0.01f
                                    ? $"{MsrHardwareSpecs.FormatStorageTb(totalPhysUsedTb)} ({bucket.ReplicaReservedTb:F0}T snap) / {MsrHardwareSpecs.FormatStorageTb(bucket.UsableTb)}"
                                    : $"{MsrHardwareSpecs.FormatStorageTb(totalPhysUsedTb)} / {MsrHardwareSpecs.FormatStorageTb(bucket.UsableTb)} ({physFrac * 100f:F0}%)";
                        }
                        else
                        {
                            float afterLive = isIncomingPoolDrainPreview ? previewLiveTb : bucket.LiveTb;
                            float afterUsable = isIncomingPoolDrainPreview ? bucket.ActiveOnlyUsableTb : remActiveUsableTb;
                            string afterPct = drainWouldOverflow ? ">100%" : $"{projDrainPhysFrac * 100f:F0}%";
                            capRight = $"after: {MsrHardwareSpecs.FormatStorageTb(afterLive)} / {MsrHardwareSpecs.FormatStorageTb(afterUsable)} ({afterPct})";
                        }
                        string capLeftLbl = snapDominated ? "Snapshots" : "Capacity";
                        if (!GaugeTextFits(capLeftLbl, capRight, capBarW))
                            capRight = projDrainPhysFrac < 0f
                                ? $"{totalPhysUsedTb:F1} / {bucket.UsableTb:F0} TB"
                                : drainWouldOverflow ? "after: >100%" : $"after: {projDrainPhysFrac * 100f:F0}%";

                        Vector4 capFillCol = (critCow || drainWouldOverflow) ? MsrImGuiStyle.StatusErr
                                           : (highCow || overReserved) ? MsrImGuiStyle.StatusWarn
                                           : snapDominated ? MsrImGuiStyle.AccentViolet
                                           : MsrImGuiStyle.AccentCyan;

                        if (DrawPoolHeaderGauge(
                            $"##zp_cap_{poolIdx}",
                            rowOrigin,
                            capBarW,
                            capLeftLbl,
                            capRight,
                            physFrac,
                            resPhysFrac,
                            MsrStorageArrayMath.ZfsCowOptimalCeilingFrac,
                            capFillCol,
                            overReserved,
                            projDrainPhysFrac,
                            drainWouldOverflow))
                        {
                            string snapHint = bucket.ReplicaReservedTb > 0.01f
                                ? $" · Replica snapshots {MsrHardwareSpecs.FormatStorageTb(bucket.ReplicaReservedTb)} (1.08x)"
                                : string.Empty;
                            MsrImGuiWidgets.SetHoverHint(
                                $"Written {MsrHardwareSpecs.FormatStorageTb(totalPhysUsedTb)} of {MsrHardwareSpecs.FormatStorageTb(bucket.UsableTb)} ({physFrac * 100f:F0}%){snapHint} · " +
                                $"Reserved {MsrHardwareSpecs.FormatStorageTb(bucket.ReservedTb)} of {MsrHardwareSpecs.FormatStorageTb(bucket.UsableTb * effThin)} ({MsrHypervisorEngine.FormatSanThinRatioShort(effThin)}) · " +
                                "Tick at 80%: above it, writes slow down",
                                MsrHintTone.Metric, "ZFS");
                        }

                        float ioFrac = bucket.EffectiveIoGbps > 0.01f ? (bucket.LiveIoGbps / bucket.EffectiveIoGbps) : 0f;
                        string waitTxt = bucket.WorstDelayMs > 0.1f ? $"+{bucket.WorstDelayMs:F0} ms" : "0 ms";
                        string ioRight = bucket.WorstDelayMs > 0.1f
                            ? $"{bucket.LiveIoGbps:F1} / {bucket.EffectiveIoGbps:F1} GB/s · {waitTxt}"
                            : $"{bucket.LiveIoGbps:F1} / {bucket.EffectiveIoGbps:F1} GB/s";
                        Vector4 ioFillCol = (ioFrac >= 0.95f || bucket.WorstDelayMs > 15f) ? MsrImGuiStyle.StatusErr
                                          : (ioFrac > 0.75f || bucket.WorstDelayMs > 2f) ? MsrImGuiStyle.StatusWarn
                                          : MsrImGuiStyle.AccentCyan;
                        if (!GaugeTextFits("I/O", ioRight, ioBarW))
                            ioRight = $"{bucket.LiveIoGbps:F1} / {bucket.EffectiveIoGbps:F1} GB/s";

                        if (DrawPoolHeaderGauge(
                            $"##zp_io_{poolIdx}",
                            new Vector2(rowOrigin.x + capBarW + gapW, rowOrigin.y),
                            ioBarW,
                            "I/O",
                            ioRight,
                            ioFrac,
                            0f,
                            0.75f,
                            ioFillCol,
                            overReserved: false,
                            projDrainFrac: -1f,
                            projOverflow: false))
                        {
                            string txgPart = bucket.ActiveTxgFlushGBps > 0.02f
                                ? $" · TXG Flush {bucket.ActiveTxgFlushGBps:F1} GB/s"
                                : string.Empty;
                            MsrImGuiWidgets.SetHoverHint(
                                $"Live I/O {bucket.LiveIoGbps:F2} of {bucket.EffectiveIoGbps:F2} GB/s ({ioFrac * 100f:F0}%) (R {bucket.LiveReadIoGbps:F2} · W {bucket.LiveWriteIoGbps:F2} GB/s){txgPart} · Longest wait {waitTxt} · Tick at 75%: above it, I/O starts to wait",
                                MsrHintTone.Metric, "ZFS");
                        }

                        // Bar 3: Active task / HA Healing / Replication / Backups / HA Fault-Domain / VDEV Protection
                        ResolveThirdPoolBar(
                            bucket, topoShort, thirdBarW,
                            out string bar3Left, out string bar3Right, out float bar3Frac,
                            out Vector4 bar3FillCol, out Vector4 bar3LeftCol, out Vector4 bar3RightCol,
                            out string bar3Hint, out string bar3Tag, out bool bar3ClickOpensRepl);
                        Vector2 bar3Pos = new Vector2(rowOrigin.x + capBarW + gapW + ioBarW + gapW, rowOrigin.y);
                        bool bar3Hovered = DrawPoolHeaderGauge(
                            $"##zp_b3_{poolIdx}",
                            bar3Pos,
                            thirdBarW,
                            bar3Left,
                            bar3Right,
                            bar3Frac,
                            0f,
                            0f,
                            bar3FillCol,
                            overReserved: false,
                            projDrainFrac: -1f,
                            projOverflow: false,
                            leftLabelCol: bar3LeftCol,
                            rightTextCol: bar3RightCol);
                        if (bar3ClickOpensRepl && !ctx.ViewOnly && ImGui.IsItemClicked())
                            _pendingOpenReplPoolIdx = poolIdx;
                        if (bar3Hovered && !string.IsNullOrEmpty(bar3Hint))
                            MsrImGuiWidgets.SetHoverHint(bar3Hint, MsrHintTone.Info, bar3Tag);

                        float gaugeH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 11f);
                        ImGui.SetCursorScreenPos(rowOrigin);
                        ImGui.Dummy(new Vector2(fullBarRowW, gaugeH));
                    }

                    // Row 3: only when something needs attention. Independent of hover, so it never moves under the mouse.
                    CollectPoolProblems(snap, bucket, physFrac, overReserved);
                    if (_poolProblems.Count > 0)
                    {
                        ImGui.Spacing();
                        long showShelf = DrawPoolProblemLine(ctx, snap, grp, bucket, poolIdx, ImGui.GetContentRegionAvail().x - padR, ref localFeedback);
                        if (showShelf != 0L && showShelf != _selectedStorageRefId) jumpToVdevId = showShelf;
                    }
                });

            isCollapsed = localCollapsed;
            feedback = localFeedback;

            if (jumpToVdevId != 0L)
            {
                isCollapsed = false;
                if (_selectedStorageRefId == jumpToVdevId)
                {
                    _selectedStorageRefId = 0L;
                }
                else
                {
                    _selectedStorageRefId = jumpToVdevId;
                    _scrollToDrawerPending = true;
                }
            }
            return accentCol;
        }

        private const string MoveDataLabel = "Migrate ZVOLs...";

        private static bool PoolMenuItem(string label, bool enabled, string hint, string hintTag)
        {
            if (!enabled) ImGui.BeginDisabled(true);
            bool clicked = ImGui.Selectable(label) && enabled;
            if (!enabled) ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                MsrImGuiWidgets.SetHoverHint(hint, MsrHintTone.Info, hintTag);
            return clicked;
        }

        private static void ResolvePoolProtectionBadge(PoolBucket b, out string text, out Vector4 col, out string hint)
        {
            // Streamlined title-row tag: short role/RF pill; detailed target, RPO & fault-domain text lives in Bar 3.
            if (b.RedundancyMode != MsrStoragePoolRedundancyMode.SingleHostOpenZfs)
            {
                int rf = MsrStorageHaMirrorMath.GetReplicationFactor(b.RedundancyMode);
                text = rf == 3 ? "RF=3" : "RF=2";
                if (b.HealingHaCopyCount > 0)
                {
                    col = MsrImGuiStyle.AccentCyan;
                    hint = $"Multi-host HA ({text}) — {b.HealingHaCopyCount} peer copy healing ({b.HaDirtyGbSum:F1} GB left).";
                }
                else if (b.HaFaultStatus == MsrHaFaultDomainStatus.Protected)
                {
                    col = MsrImGuiStyle.StatusOk;
                    hint = $"Multi-host HA ({text}) — {b.DistinctRackCount} racks · {b.DistinctWiredPowerFeedCount} power feeds. Survives {rf - 1} whole VDEV host/rack outage at 0.0s downtime.";
                }
                else
                {
                    col = MsrImGuiStyle.StatusWarn;
                    hint = b.HaFaultStatus == MsrHaFaultDomainStatus.SingleRackRisk
                        ? $"Multi-host HA ({text}) — all VDEVs sit in 1 physical 12U Rack."
                        : b.HaFaultStatus == MsrHaFaultDomainStatus.PartialSharedPower
                            ? $"Multi-host HA ({text}) — racks share a power feed (or a rack is unwired)."
                            : $"Multi-host HA ({text}) — degraded ({b.OnlineActivePopulatedCount}/{rf} active VDEVs).";
                }
                return;
            }

            if (!string.IsNullOrEmpty(b.ReplicaTargetStored))
            {
                string tgt = MsrStorageArrayMath.FormatPoolDisplayName(b.ReplicaTargetStored);
                text = "ZFS SEND";
                if (b.HasAwaitingReplicaFailover && MsrStorageHaMirrorMath.CanInterceptStage2DataLoss(b.ReplicationState))
                {
                    col = MsrImGuiStyle.StatusErr;
                    hint = $"Primary faulted — Replica '{tgt}' holds a valid snapshot ready for ~4s Failover.";
                }
                else if (b.ReplicationState != null && b.ReplicationState.IsPausedStale)
                {
                    col = MsrImGuiStyle.StatusWarn;
                    hint = $"Async ZFS snapshots to '{tgt}' are paused (target full or offline).";
                }
                else
                {
                    col = MsrImGuiStyle.AccentCyan;
                    hint = $"Async ZFS snapshots to '{tgt}' every {b.SnapshotRpoSeconds}s ({(b.AutoFailoverEnabled ? "Auto-Failover ON" : "Manual Failover")}).";
                }
                return;
            }

            if (b.IsReplicaTarget)
            {
                text = "ZFS RECV";
                col = MsrImGuiStyle.AccentViolet;
                hint = b.IncomingReplicaSources.Count > 0
                    ? $"ZFS Recv target receiving {b.IncomingReplicaSources.Count} snapshot stream(s) ({MsrHardwareSpecs.FormatStorageTb(b.ReplicaReservedTb)} reserved)."
                    : "Dedicated ZFS Recv zpool receiving async snapshots.";
                return;
            }

            text = null;
            col = MsrImGuiStyle.TextMuted;
            hint = null;
        }

        private static void ResolveThirdPoolBar(
            PoolBucket b,
            string topoShort,
            float barW,
            out string leftLabel,
            out string rightText,
            out float frac,
            out Vector4 fillCol,
            out Vector4 leftCol,
            out Vector4 rightCol,
            out string hint,
            out string hintTag,
            out bool clickOpensRepl)
        {
            clickOpensRepl = false;
            leftCol = MsrImGuiStyle.TextMuted;
            rightCol = MsrImGuiStyle.TextPrimary;
            hintTag = "ZFS";

            // 1. Active transfer / repair task
            bool hasActiveTask = b.InitVdevCount > 0 || b.MovingZvolCount > 0 ||
                                 b.DrainingVdevCount > 0 || b.ResilverVdevCount > 0 ||
                                 (b.ReplicationState != null && b.ReplicationState.IsSeeding);
            if (hasActiveTask)
            {
                ResolvePoolActivity(b, topoShort, out leftLabel, out frac, out float rate, out hint, withHint: true);
                rightText = rate > 0.01f ? $"{frac * 100f:F0}% · {rate:F1} GB/s" : $"{frac * 100f:F0}%";
                fillCol = MsrImGuiStyle.AccentCyan;
                leftCol = MsrImGuiStyle.AccentCyan;
                if (b.ReplicationState != null && b.ReplicationState.IsSeeding && b.InitVdevCount == 0 && b.MovingZvolCount == 0 && b.DrainingVdevCount == 0 && b.ResilverVdevCount == 0)
                {
                    leftLabel = $"Seed -> {MsrStorageArrayMath.FormatPoolDisplayName(b.ReplicaTargetStored)}";
                    if (!GaugeTextFits(leftLabel, rightText, barW))
                        leftLabel = "Seeding";
                    clickOpensRepl = true;
                    hintTag = "ZFS REPLICA";
                }
                return;
            }

            // 2. Stage 3 HA peer healing
            if (b.HealingHaCopyCount > 0)
            {
                leftLabel = b.HealingHaCopyCount == 1 ? "HA Heal (1 copy)" : $"HA Heal ({b.HealingHaCopyCount} copies)";
                rightText = $"{b.HaDirtyGbSum:F1} GB left";
                if (!GaugeTextFits(leftLabel, rightText, barW))
                    leftLabel = "HA Heal";
                frac = 0.65f;
                fillCol = MsrImGuiStyle.AccentCyan;
                leftCol = MsrImGuiStyle.AccentCyan;
                hint = $"{b.HealingHaCopyCount} HA peer {(b.HealingHaCopyCount == 1 ? "copy" : "copies")} catching up ({b.HaDirtyGbSum:F1} GB remaining over LAN). Full fault tolerance resumes once synced.";
                hintTag = "HA HEAL";
                return;
            }

            // 3. Stage 2 Replicated Primary (steady state, paused, or ready for failover)
            if (!string.IsNullOrEmpty(b.ReplicaTargetStored))
            {
                clickOpensRepl = true;
                hintTag = "ZFS REPLICA";
                string tgt = MsrStorageArrayMath.FormatPoolDisplayName(b.ReplicaTargetStored);
                MsrZpoolReplicationState rs = b.ReplicationState;
                leftLabel = $"ZFS Send -> {tgt}";
                string foTag = b.AutoFailoverEnabled ? " · Auto" : string.Empty;

                if (b.HasAwaitingReplicaFailover && MsrStorageHaMirrorMath.CanInterceptStage2DataLoss(rs))
                {
                    rightText = $"READY · {rs.SecondsSinceLastSnapshot:F0}s";
                    frac = 1f;
                    fillCol = MsrImGuiStyle.StatusErr;
                    leftCol = MsrImGuiStyle.StatusErr;
                    rightCol = MsrImGuiStyle.StatusErr;
                    hint = $"Primary faulted! Replica '{tgt}' holds a valid snapshot ({rs.SecondsSinceLastSnapshot:F0}s old). Click to Failover (~4s) or Restore.";
                }
                else if (rs != null && rs.IsPausedStale)
                {
                    int mins = Math.Max(1, Mathf.RoundToInt(rs.SecondsSinceLastSnapshot / 60f));
                    rightText = $"PAUSED · {mins}m";
                    frac = 1f;
                    fillCol = MsrImGuiStyle.StatusWarn;
                    leftCol = MsrImGuiStyle.StatusWarn;
                    rightCol = MsrImGuiStyle.StatusWarn;
                    hint = $"Replica '{tgt}' is full (>= 95%) or offline ({mins}m since last snap). Click to configure replication.";
                }
                else if (rs != null && rs.HasValidSnapshot)
                {
                    float rpo = Math.Max(1f, b.SnapshotRpoSeconds);
                    string rsvTxt = rs.ReservedReplicaTb > 0.01f ? $" · {MsrHardwareSpecs.FormatStorageTb(rs.ReservedReplicaTb)} reserved on '{tgt}'" : string.Empty;
                    if (rs.IsSendingIncremental)
                    {
                        leftLabel = $"Sending -> {tgt}";
                        rightText = rs.SnapshotSendTotalGb > 0.01f
                            ? $"{rs.SnapshotSendFraction * 100f:F0}% · {rs.LastReplRateGBps:F1} GB/s"
                            : $"{rs.LastReplRateGBps:F1} GB/s";
                        frac = rs.SnapshotSendTotalGb > 0.01f ? rs.SnapshotSendFraction : 0.65f;
                        fillCol = MsrImGuiStyle.AccentCyan;
                        leftCol = MsrImGuiStyle.AccentCyan;
                        hint = $"Streaming incremental ZFS snapshot (zfs send -i) to '{tgt}' ({rs.SnapshotSendRemainingGb:F0} GB left at {rs.LastReplRateGBps:F1} GB/s){rsvTxt}. Click to configure.";
                    }
                    else if (rs.SecondsSinceLastSnapshot > rpo + 15f)
                    {
                        rightText = $"LAGGING · {rs.SecondsSinceLastSnapshot:F0}s / {b.SnapshotRpoSeconds}s";
                        frac = 1f;
                        fillCol = MsrImGuiStyle.StatusWarn;
                        leftCol = MsrImGuiStyle.StatusWarn;
                        rightCol = MsrImGuiStyle.StatusWarn;
                        hint = $"Snapshot overdue ({rs.SecondsSinceLastSnapshot:F0}s vs {b.SnapshotRpoSeconds}s RPO) — waiting on LAN switch or '{tgt}' spare I/O headroom{rsvTxt}. Click to configure.";
                    }
                    else
                    {
                        rightText = $"{rs.SecondsSinceLastSnapshot:F0}s / {b.SnapshotRpoSeconds}s{foTag}";
                        frac = Mathf.Clamp01(rs.SecondsSinceLastSnapshot / rpo);
                        fillCol = MsrImGuiStyle.StatusOk;
                        leftCol = MsrImGuiStyle.AccentCyan;
                        hint = $"Synced {rs.SecondsSinceLastSnapshot:F0}s ago (RPO {b.SnapshotRpoSeconds}s){rsvTxt} · {(b.AutoFailoverEnabled ? "Auto-Failover ON (12s)" : "Manual Failover (~4s)")}. Click to configure.";
                    }
                }
                else
                {
                    rightText = $"ARMED · {b.SnapshotRpoSeconds}s";
                    frac = 0.15f;
                    fillCol = MsrImGuiStyle.AccentCyan;
                    leftCol = MsrImGuiStyle.AccentCyan;
                    hint = $"Replication armed to '{tgt}' (RPO {b.SnapshotRpoSeconds}s). Click to configure.";
                }
                if (!GaugeTextFits(leftLabel, rightText, barW))
                {
                    string shortLeft = $"-> {tgt}";
                    leftLabel = GaugeTextFits(shortLeft, rightText, barW) ? shortLeft : "ZFS Send";
                }
                return;
            }

            // 4. ZFS Recv Target pool
            if (b.IsReplicaTarget || b.IncomingReplicaSources.Count > 0)
            {
                clickOpensRepl = true;
                hintTag = "ZFS RECV";
                int streams = b.IncomingReplicaSources.Count;
                int seedingCnt = 0;
                for (int i = 0; i < streams; i++)
                    if (b.IncomingReplicaSources[i].ReplicationState != null && b.IncomingReplicaSources[i].ReplicationState.IsSeeding) seedingCnt++;
                leftLabel = "ZFS Recv";
                rightText = seedingCnt > 0
                    ? $"{streams} stream{(streams == 1 ? "" : "s")} · {seedingCnt} seeding"
                    : $"{streams} stream{(streams == 1 ? "" : "s")} · {MsrHardwareSpecs.FormatStorageTb(b.ReplicaReservedTb)}";
                if (!GaugeTextFits(leftLabel, rightText, barW))
                {
                    rightText = seedingCnt > 0
                        ? $"{streams} str · {seedingCnt} seed"
                        : $"{streams} str · {MsrHardwareSpecs.FormatStorageTb(b.ReplicaReservedTb)}";
                }
                frac = b.UsableTb > 0.01f ? Mathf.Clamp01(b.ReplicaReservedTb / b.UsableTb) : 0f;
                fillCol = MsrImGuiStyle.AccentViolet;
                leftCol = MsrImGuiStyle.AccentViolet;
                hint = $"ZFS Recv target holding {MsrHardwareSpecs.FormatStorageTb(b.ReplicaReservedTb)} of snapshots across {streams} incoming stream(s).";
                return;
            }

            // 5. Stage 3 Multi-Host HA Pool (RF=2 / RF=3)
            if (b.RedundancyMode != MsrStoragePoolRedundancyMode.SingleHostOpenZfs)
            {
                int rf = MsrStorageHaMirrorMath.GetReplicationFactor(b.RedundancyMode);
                leftLabel = rf == 3 ? "HA Quorum (RF=3)" : "HA Mirror (RF=2)";
                hintTag = "HA STORAGE";
                switch (b.HaFaultStatus)
                {
                    case MsrHaFaultDomainStatus.Protected:
                        rightText = $"Protected ({b.DistinctRackCount}R · {b.DistinctWiredPowerFeedCount} PWR)";
                        frac = 1f;
                        fillCol = MsrImGuiStyle.StatusOk;
                        leftCol = MsrImGuiStyle.StatusOk;
                        hint = $"Survives {rf - 1} whole Storage Host OR full 12U Rack / APC power outage at 0.0s downtime.";
                        break;
                    case MsrHaFaultDomainStatus.PartialSharedPower:
                        rightText = $"Shared PWR ({b.DistinctRackCount}R)";
                        frac = 0.65f;
                        fillCol = MsrImGuiStyle.StatusWarn;
                        leftCol = MsrImGuiStyle.StatusWarn;
                        rightCol = MsrImGuiStyle.StatusWarn;
                        hint = "VDEVs sit across separate racks but share one power bus (or a rack is unwired). Wire racks to distinct APCs/Transformers.";
                        break;
                    case MsrHaFaultDomainStatus.SingleRackRisk:
                        rightText = "Single-Rack Risk";
                        frac = 0.45f;
                        fillCol = MsrImGuiStyle.StatusWarn;
                        leftCol = MsrImGuiStyle.StatusWarn;
                        rightCol = MsrImGuiStyle.StatusWarn;
                        hint = "All VDEVs sit in 1 physical 12U Rack — survives 1 VDEV host loss, NOT a rack power/cooling outage.";
                        break;
                    default:
                        rightText = $"Degraded ({b.OnlineActivePopulatedCount}/{rf})";
                        frac = Mathf.Clamp01((float)b.OnlineActivePopulatedCount / rf);
                        fillCol = MsrImGuiStyle.StatusErr;
                        leftCol = MsrImGuiStyle.StatusErr;
                        rightCol = MsrImGuiStyle.StatusErr;
                        hint = $"Needs {rf} online healthy VDEVs for full {rf}-way host-loss survival.";
                        break;
                }
                if (!GaugeTextFits(leftLabel, rightText, barW))
                {
                    leftLabel = rf == 3 ? "HA RF=3" : "HA RF=2";
                    if (b.HaFaultStatus == MsrHaFaultDomainStatus.Protected && !GaugeTextFits(leftLabel, rightText, barW))
                        rightText = $"{b.DistinctRackCount}R · {b.DistinctWiredPowerFeedCount} PWR";
                }
                return;
            }

            // 6. Plain Single-Host pool: show VDEV disk-fault redundancy cleanly
            leftLabel = "Redundancy";
            hintTag = "VDEV";
            if (b.HasOfflineVdev)
            {
                rightText = "Faulted";
                frac = 0f;
                fillCol = MsrImGuiStyle.StatusErr;
                rightCol = MsrImGuiStyle.StatusErr;
                hint = "A VDEV in this pool is faulted — replace failed SSDs and resync affected ZVOLs.";
            }
            else if (b.HasDegradedVdev)
            {
                rightText = "Degraded · 0 spares";
                frac = 0.35f;
                fillCol = MsrImGuiStyle.StatusWarn;
                rightCol = MsrImGuiStyle.StatusWarn;
                hint = "A VDEV lost parity redundancy — replace the failed SSD before another drive fails.";
            }
            else if (b.VdevMode == MsrRaidMode.Jbod)
            {
                rightText = "Stripe · No parity!";
                frac = 0.25f;
                fillCol = MsrImGuiStyle.StatusWarn;
                rightCol = MsrImGuiStyle.StatusWarn;
                hint = "Stripe (RAID0) has zero parity — any single SSD failure faults that VDEV.";
            }
            else
            {
                int tol = MsrStorageArrayMath.GetFaultTolerance(b.VdevMode);
                rightText = b.VdevMode == MsrRaidMode.Raid6 ? "RAIDZ2 · 2 SSDs"
                          : b.VdevMode == MsrRaidMode.Raid10 ? "Mirrors · 1/pair"
                          : "RAIDZ1 · 1 SSD";
                frac = 1f;
                fillCol = MsrImGuiStyle.StatusOk;
                hint = $"Survives {tol} failed SSD(s) per VDEV ({topoShort}). Enable ZFS Replication or HA Mirror for whole-host/rack survival.";
            }
        }

        /// <summary>The running task to show on the pool card. With several, the first is shown and "+n" counts the rest.</summary>
        private static void ResolvePoolActivity(PoolBucket b, string topoShort, out string label, out float frac, out float rateGBps, out string hint, bool withHint = false)
        {
            bool seeding = b.ReplicationState != null && b.ReplicationState.IsSeeding;
            int kinds = (b.InitVdevCount > 0 ? 1 : 0) + (b.MovingZvolCount > 0 ? 1 : 0) +
                        (b.DrainingVdevCount > 0 ? 1 : 0) + (b.ResilverVdevCount > 0 ? 1 : 0) + (seeding ? 1 : 0);
            rateGBps = 0f;
            if (b.InitVdevCount > 0)
            {
                frac = b.InitProgressSum / b.InitVdevCount;
                rateGBps = b.InitRateSum;
                label = "Initializing";
                hint = !withHint ? null : $"Initializing {b.InitVdevCount} VDEV(s) as {topoShort}; fenced until geometry init reaches 100%.";
            }
            else if (b.MovingZvolCount > 0)
            {
                frac = b.MovingProgressSum / b.MovingZvolCount;
                rateGBps = b.MovingRateSum;
                bool toPool = !string.IsNullOrEmpty(b.DrainingToPoolDisplay);
                label = toPool ? $"Sending -> {b.DrainingToPoolDisplay}" : "Rebalancing";
                hint = !withHint ? null : toPool
                    ? $"Migrating {b.MovingZvolCount} ZVOL(s) to '{b.DrainingToPoolDisplay}' (zfs send/recv). Workloads stay online."
                    : $"Rebalancing {b.MovingZvolCount} ZVOL(s) across active VDEVs in this zpool. Workloads stay online.";
            }
            else if (b.DrainingVdevCount > 0)
            {
                frac = b.DrainingProgressSum / b.DrainingVdevCount;
                bool toPool = !string.IsNullOrEmpty(b.PendingPoolMoveDisplay);
                label = toPool ? "Evacuating VDEV" : "Draining VDEV";
                hint = !withHint ? null : toPool
                    ? $"Evacuating {b.DrainingVdevCount} VDEV(s) into '{b.DisplayName}', then attaching to '{b.PendingPoolMoveDisplay}'."
                    : $"Draining {b.DrainingVdevCount} VDEV(s) onto sibling VDEVs in '{b.DisplayName}' before offline maintenance.";
            }
            else if (b.ResilverVdevCount > 0)
            {
                frac = b.ResilverProgressSum / Math.Max(1, b.ResilverVdevCount);
                rateGBps = b.ResilverRateSum;
                label = "Resilvering";
                hint = !withHint ? null : $"Resilvering live parity blocks on {b.ResilverVdevCount} VDEV(s).";
            }
            else
            {
                frac = b.ReplicationState != null ? b.ReplicationState.SeedFraction : 0f;
                rateGBps = b.ReplicationState != null ? b.ReplicationState.LastReplRateGBps : 0f;
                label = "Seeding replica";
                hint = !withHint ? null : $"Seeding initial ZFS snapshot to '{MsrStorageArrayMath.FormatPoolDisplayName(b.ReplicaTargetStored)}' (scavenger I/O, 0 ms VM lag).";
            }
            frac = Mathf.Clamp01(frac);

            if (kinds > 1)
            {
                label = $"{label} +{kinds - 1}";
                if (withHint && b.MovingZvolCount > 0 && b.InitVdevCount > 0) hint += $" Also migrating {b.MovingZvolCount} ZVOL(s).";
                if (withHint && b.DrainingVdevCount > 0 && b.InitVdevCount + b.MovingZvolCount > 0) hint += $" Also draining {b.DrainingVdevCount} VDEV(s).";
                if (withHint && b.ResilverVdevCount > 0) hint += $" Also resilvering {b.ResilverVdevCount} VDEV(s): {b.ResilverProgressSum / b.ResilverVdevCount * 100f:F0}%.";
            }
        }

        // =====================================================================
        // POOL PROBLEM LINE (most urgent problem + the button that fixes it)
        // =====================================================================
        private enum PoolFix : byte
        {
            None = 0,
            ShowShelf = 1,
            ShowRack = 2,
            AssignShelf = 3,
            Resync = 4,
            FailoverReplica = 5,
            RestoreReplica = 6
        }

        private struct PoolProblem
        {
            public MsrTone Tone;
            public string Text;
            public string Hint;
            public PoolFix Fix;
            public MsrGroupMemberSnapshot Shelf;
            public int ContractId;
            public string ContractLabel;
        }

        private readonly List<PoolProblem> _poolProblems = new List<PoolProblem>(8);

        private void AddShelfProblem(MsrTone tone, MsrGroupMemberSnapshot first, int count, string text, string hint, PoolFix fix = PoolFix.ShowShelf)
        {
            string who = count > 1 ? $"{first.Unit.DisplayName} (+{count - 1} more)" : first.Unit.DisplayName;
            _poolProblems.Add(new PoolProblem { Tone = tone, Text = $"{who} {text}", Hint = hint, Fix = fix, Shelf = first });
        }

        /// <summary>Fills <see cref="_poolProblems"/>, most urgent first. A shelf is listed once, under its worst problem.</summary>
        private void CollectPoolProblems(MsrNetworkSnapshot snap, PoolBucket bucket, float physFrac, bool overReserved)
        {
            _poolProblems.Clear();
            if (bucket.TotalMemberCount == 0) return;

            MsrGroupMemberSnapshot rackOff = null, offline = null, degraded = null, dead = null, evicted = null, narrow = null, bare = null;
            int rackOffN = 0, offlineN = 0, degradedN = 0, deadN = 0, evictedN = 0, narrowN = 0, bareN = 0;
            int minSsds = MsrStorageArrayMath.GetMinLogicalMembers(bucket.VdevMode);
            for (int i = 0; i < bucket.AllPoolMembers.Count; i++)
            {
                MsrGroupMemberSnapshot m = bucket.AllPoolMembers[i];
                MsrUnitSnapshot u = m.Unit;
                bool initializing = u.ArrayRebuildingBayIndex == MsrStorageArrayState.VdevFormatInitIndex;
                if (m.Rack != null && (!m.Rack.IsOnline || m.Rack.IsHalted)) { if (rackOffN++ == 0) rackOff = m; }
                else if (u.SsdCount == 0) { if (bareN++ == 0) bare = m; }
                else if (u.ArrayHealth == MsrArrayHealth.Offline) { if (offlineN++ == 0) offline = m; }
                else if (u.ArrayHealth == MsrArrayHealth.Degraded) { if (degradedN++ == 0) degraded = m; }
                else if (u.ArrayEvictedFailedBayMask != 0) { if (evictedN++ == 0) evicted = m; }
                else if (u.FailedDriveCount > 0) { if (deadN++ == 0) dead = m; }
                else if (!initializing && u.SsdCount < minSsds) { if (narrowN++ == 0) narrow = m; }
            }

            // Stage 2 Disaster Recovery priority alerts (Failover to Replica / Restore Primary from Replica)
            if (MsrStorageHaMirrorMath.CanInterceptStage2DataLoss(bucket.ReplicationState))
            {
                string repDisp = MsrStorageArrayMath.FormatPoolDisplayName(bucket.ReplicaTargetStored);
                if (bucket.HasAwaitingReplicaFailover || bucket.HasFaultedOrOfflineWorkload || bucket.HasOfflineVdev)
                {
                    bool canLocalRestore = bucket.HasAwaitingReplicaFailover && bucket.OnlineActivePopulatedCount > 0;
                    _poolProblems.Add(new PoolProblem
                    {
                        Tone = MsrTone.Danger,
                        Text = canLocalRestore
                            ? $"Primary recovered — restore faulted ZVOLs locally from '{repDisp}' (LAN) or failover"
                            : $"Primary outage intercepted — Replica '{repDisp}' holds valid snapshot ({bucket.ReplicationState.SecondsSinceLastSnapshot:F0}s old)",
                        Hint = canLocalRestore
                            ? "Local LAN/SAN restore recovers data at 5-40 GB/s without WAN Resync, or open Replicate... to Failover."
                            : $"Click 'Failover to Replica (~4s)' to promote '{repDisp}' and resume contracts cleanly.",
                        Fix = canLocalRestore ? PoolFix.RestoreReplica : PoolFix.FailoverReplica
                    });
                }
                else if (bucket.ReplicationState.IsPausedStale)
                {
                    _poolProblems.Add(new PoolProblem
                    {
                        Tone = MsrTone.Warn,
                        Text = $"Replica '{repDisp}' is stale/full (>= 95% or offline) — snapshots paused",
                        Hint = $"Add SSD capacity or restore power to '{repDisp}' to resume ZFS snapshots."
                    });
                }
            }

            // Stage 3 Multi-Host HA Fault-Domain advisories
            if (bucket.RedundancyMode != MsrStoragePoolRedundancyMode.SingleHostOpenZfs)
            {
                int rf = MsrStorageHaMirrorMath.GetReplicationFactor(bucket.RedundancyMode);
                if (bucket.HaFaultStatus == MsrHaFaultDomainStatus.UnderReplicated)
                    _poolProblems.Add(new PoolProblem
                    {
                        Tone = MsrTone.Warn,
                        Text = $"HA pool degraded ({bucket.OnlineActivePopulatedCount}/{rf} active VDEVs)",
                        Hint = $"Add or restore VDEVs so {rf} distinct VDEVs are online for full host-loss survival."
                    });
                else if (bucket.HaFaultStatus == MsrHaFaultDomainStatus.SingleRackRisk)
                    _poolProblems.Add(new PoolProblem
                    {
                        Tone = MsrTone.Warn,
                        Text = "HA single-rack risk — all VDEVs sit in 1 physical 12U Rack",
                        Hint = $"Spread HA VDEVs across {rf}+ separate 12U Racks so a rack outage causes 0.0s downtime."
                    });
                else if (bucket.HaFaultStatus == MsrHaFaultDomainStatus.PartialSharedPower)
                    _poolProblems.Add(new PoolProblem
                    {
                        Tone = MsrTone.Warn,
                        Text = "HA shared power feed — racks share one power bus (or a rack is unwired)",
                        Hint = "Wire HA racks behind separate APCs/Transformers (PWR-A / PWR-B) to survive a power bus trip."
                    });
            }

            if (rackOff != null)
                AddShelfProblem(MsrTone.Danger, rackOff, rackOffN, "is offline: its rack is down",
                    $"Rack '{rackOff.Rack.DisplayName}' has no power or stopped because of heat.", PoolFix.ShowRack);
            if (offline != null)
                AddShelfProblem(MsrTone.Danger, offline, offlineN, "is faulted: exceeded VDEV parity tolerance",
                    "VDEV blocks are unavailable. Replace the failed SSDs, then resync the affected ZVOLs.");
            if (degraded != null)
                AddShelfProblem(MsrTone.Danger, degraded, degradedN,
                    degraded.Unit.FailedDriveCount > 0 ? "is degraded: replace failed SSD" : "is degraded: seat replacement SSD",
                    "Zero parity margin left — one more failed SSD will fault this VDEV.");
            if (dead != null)
                AddShelfProblem(MsrTone.Danger, dead, deadN, "has a failed SSD: replace it",
                    "Pull the 0% SMART SSD and insert a healthy replacement to trigger resilver.");

            int resyncN = 0;
            PoolZvolRow resyncZv = default;
            for (int i = 0; i < bucket.Zvols.Count; i++)
            {
                if (!bucket.Zvols[i].NeedsResync) continue;
                if (resyncN++ == 0) resyncZv = bucket.Zvols[i];
            }
            if (resyncN > 0)
            {
                _poolProblems.Add(new PoolProblem
                {
                    Tone = MsrTone.Danger,
                    Text = resyncN == 1 ? $"'{resyncZv.Label}' lost data: resync it" : $"{resyncN} ZVOLs lost data: resync them",
                    Hint = resyncN == 1
                        ? "Downloads the lost blocks again over WAN."
                        : "Use 'Resync from WAN' on each ZVOL in the list below.",
                    Fix = resyncN == 1 && !resyncZv.IsRdDataset ? PoolFix.Resync : PoolFix.None,
                    ContractId = resyncZv.ContractId,
                    ContractLabel = resyncZv.Label
                });
            }

            bool full = bucket.HasFullVdev || physFrac >= 0.995f;
            if (full || physFrac >= MsrStorageArrayMath.ZfsCowOptimalCeilingFrac || overReserved)
                AddCapacityProblem(snap, bucket, physFrac, full);

            if (evicted != null)
                AddShelfProblem(MsrTone.Warn, evicted, evictedN, "has a dead SSD to pull",
                    "A hot spare took over, so the data is safe. Swap the dead SSD to get a spare back.");
            if (narrow != null)
                AddShelfProblem(MsrTone.Warn, narrow, narrowN,
                    $"has {narrow.Unit.SsdCount} SSD{(narrow.Unit.SsdCount == 1 ? "" : "s")}, {MsrStorageArrayMath.FormatRaidModeShort(bucket.VdevMode)} needs {minSsds}",
                    "Add SSDs, or change the VDEV layout in the '...' menu while the pool is empty.");
            if (bare != null)
                AddShelfProblem(MsrTone.Warn, bare, bareN, "has no SSDs", "Insert NVMe SSDs in its front bays to add capacity.");
            if (bucket.MaintCount > 0 && bucket.OnlineActiveCount == 0)
                _poolProblems.Add(new PoolProblem
                {
                    Tone = MsrTone.Warn,
                    Text = "All VDEVs are offline (maintenance)",
                    Hint = "The zpool serves no I/O until you bring a VDEV back online."
                });
        }

        private void AddCapacityProblem(MsrNetworkSnapshot snap, PoolBucket bucket, float physFrac, bool full)
        {
            bool low = physFrac >= MsrStorageArrayMath.ZfsCowOptimalCeilingFrac;
            string what = full ? "zpool is full" : low ? $"zpool at {physFrac * 100f:F0}% (CoW >80%)" : "Thin quota exceeds zpool capacity";

            PoolFix fix = PoolFix.None;
            string advice;
            if (bucket.MovingZvolCount > 0 && !string.IsNullOrEmpty(bucket.DrainingToPoolDisplay))
            {
                advice = $"ZVOLs migrating to {bucket.DrainingToPoolDisplay}";
            }
            else
            {
                bool canMove = HasPoolWithRoomFor(bucket);
                bool freeShelf = HasUnassignedShelf(snap);
                // "Migrate ZVOLs..." already has its button right above this line. New VDEVs join the default pool, so for a
                // named pool migrating ZVOLs is the direct fix and gets no second button either.
                fix = freeShelf && (bucket.IsDefaultPool || !canMove) ? PoolFix.AssignShelf : PoolFix.None;
                advice = freeShelf && canMove ? "assign a VDEV or migrate ZVOLs"
                       : freeShelf ? "assign a 2U VDEV"
                       : canMove ? "migrate ZVOLs to another zpool"
                       : "rack another 2U VDEV";
            }

            string hint = full
                ? "Allocation stalled (ENOSPC) — hosted ZVOLs are queuing I/O."
                : low
                    ? "Copy-on-Write metaslab fragmentation slows writes above 80% full."
                    : "Reserved ZVOL quota exceeds physical pool capacity.";
            if (fix == PoolFix.AssignShelf && !bucket.IsDefaultPool)
                hint += $" New VDEVs join {MsrStorageArrayMath.DefaultPoolLabel}; select one and use 'Move to zpool...' to attach it here.";

            _poolProblems.Add(new PoolProblem
            {
                Tone = full || physFrac >= MsrStorageArrayMath.ZfsCowWarnCeilingFrac ? MsrTone.Danger : MsrTone.Warn,
                Text = $"{what}: {advice}",
                Hint = hint,
                Fix = fix
            });
        }

        /// <summary>Same limits as the "Move data..." destination list.</summary>
        private bool HasPoolWithRoomFor(PoolBucket src)
        {
            if (src.Zvols.Count == 0 || src.HasOfflineVdev) return false;
            float moveTb = src.MovableLiveTb;
            for (int i = 0; i < _poolBuckets.Count; i++)
            {
                PoolBucket dst = _poolBuckets[i];
                if (!ReferenceEquals(dst, src) && PoolFits(dst, moveTb)) return true;
            }
            return false;
        }

        private static bool PoolFits(PoolBucket dst, float addLiveTb)
        {
            if (dst.OnlineActivePopulatedCount <= 0 || dst.ActiveOnlyUsableTb <= 0.05f) return false;
            if (addLiveTb <= 0.05f) return true;
            return dst.ActiveOnlyUsableTb - dst.LiveTb >= addLiveTb - 0.05f &&
                   dst.LiveTb + addLiveTb <= dst.ActiveOnlyUsableTb * 0.985f;
        }

        private static bool HasUnassignedShelf(MsrNetworkSnapshot snap)
        {
            List<MsrGroupMemberSnapshot> free = snap.UnassignedGroup.Members;
            for (int i = 0; i < free.Count; i++)
            {
                if (free[i].Unit.Kind == MsrUnitKind.Storage2U) return true;
            }
            return false;
        }

        /// <summary>Returns the shelf to open when its button was clicked, else 0.</summary>
        private long DrawPoolProblemLine(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrGroupSnapshot grp,
            PoolBucket bucket,
            int poolIdx,
            float width,
            ref MsrTimedBanner feedback)
        {
            PoolProblem p = _poolProblems[0];
            string action = null;
            switch (p.Fix)
            {
                case PoolFix.ShowShelf:
                    if (p.Shelf.Unit.ReferenceId != _selectedStorageRefId) action = "Show disks";
                    break;
                case PoolFix.ShowRack: action = "Show rack"; break;
                case PoolFix.AssignShelf: if (!ctx.ViewOnly) action = "Assign VDEV..."; break;
                case PoolFix.Resync: if (!ctx.ViewOnly) action = "Resync from WAN"; break;
                case PoolFix.FailoverReplica: if (!ctx.ViewOnly) action = "Failover to Replica (~4s)"; break;
                case PoolFix.RestoreReplica: if (!ctx.ViewOnly) action = "Restore from Replica (LAN)"; break;
            }

            string note = _poolProblems.Count > 1 ? $"+{_poolProblems.Count - 1} more" : null;
            bool clicked = MsrKit.ActionLine($"##zp_problem_{poolIdx}", p.Tone, p.Text, note, action, out bool hovered, width);
            if (hovered)
            {
                string hint = $"{p.Text}. {p.Hint}";
                for (int i = 1; i < _poolProblems.Count; i++)
                    hint += $"\nAlso: {_poolProblems[i].Text}.";
                MsrImGuiWidgets.SetHoverHint(hint, MsrHintTone.Warn, "ZPOOL");
            }
            if (!clicked) return 0L;

            switch (p.Fix)
            {
                case PoolFix.ShowShelf:
                    return p.Shelf.Unit.ReferenceId;
                case PoolFix.ShowRack:
                    ctx.InspectRack(p.Shelf.Rack.ReferenceId, p.Shelf.Unit.ReferenceId);
                    break;
                case PoolFix.AssignShelf:
                    ctx.HardwareAssignPopup.OpenForCluster(snap, grp.GroupName, MsrAssignTypeFilter.Storage);
                    break;
                case PoolFix.Resync:
                    ResyncZvolFromWan(ctx, p.ContractId, p.ContractLabel, ref feedback);
                    break;
                case PoolFix.FailoverReplica:
                    DispatchStoragePoolOp(
                        ctx, snap, ctx.GetAnchorRackForSnapshot(snap), grp.GroupName,
                        MsrStoragePoolOp.FailoverToReplica,
                        bucket.PoolKey, bucket.VdevMode, null, 0,
                        $"Promoted Replica '{MsrStorageArrayMath.FormatPoolDisplayName(bucket.ReplicaTargetStored)}' (~4s RTO).",
                        MsrImGuiStyle.StatusOk, ref feedback);
                    break;
                case PoolFix.RestoreReplica:
                    DispatchStoragePoolOp(
                        ctx, snap, ctx.GetAnchorRackForSnapshot(snap), grp.GroupName,
                        MsrStoragePoolOp.RestoreFromReplica,
                        bucket.PoolKey, bucket.VdevMode, null, 0,
                        $"Started local LAN/SAN restore of '{bucket.DisplayName}' from Replica.",
                        MsrImGuiStyle.AccentCyan, ref feedback);
                    break;
            }
            return 0L;
        }

        private static void ResyncZvolFromWan(MsrConsoleContext ctx, int contractId, string label, ref MsrTimedBanner feedback)
        {
            if (ctx.GuardPreviewMutation("Resync from WAN")) return;
            if (ctx.Motherboard != null && !MsrUiRuntime.IsPreviewMode)
                ctx.Motherboard.SendResyncFailedVolume(contractId);
            else
                MsrHypervisorEngine.ResyncFailedVolume(contractId, out _);
            feedback.Show($"Started 35% WAN ZVOL resync for '{label}'.", 4.5f, MsrImGuiStyle.AccentCyan);
            ctx.RequestRefresh();
        }

        private const int MaxPoolChiclets = 24;
        private const float PoolChicletW = 10f;
        private const float PoolChicletGap = 3f;

        private static float MeasurePoolVdevChiclets(PoolBucket bucket)
        {
            int count = Math.Min(MaxPoolChiclets, bucket.AllPoolMembers.Count);
            return count * PoolChicletW + Math.Max(0, count - 1) * PoolChicletGap;
        }

        private long DrawPoolVdevChiclets(PoolBucket bucket)
        {
            long clickedRefId = 0L;
            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            Vector2 start = ImGui.GetCursorScreenPos();
            int count = Math.Min(MaxPoolChiclets, bucket.AllPoolMembers.Count);
            const float chipW = PoolChicletW;
            const float chipH = 15f;
            const float gap = PoolChicletGap;
            float yOff = Mathf.Max(0f, (MsrImGuiWidgets.FrameHeight - chipH) * 0.5f);

            for (int i = 0; i < count; i++)
            {
                MsrGroupMemberSnapshot m = bucket.AllPoolMembers[i];
                MsrUnitSnapshot u = m.Unit;
                float effU = u.ArrayUsableTb > 0.01f ? u.ArrayUsableTb : u.Specs.StorageTb;
                float fill = effU > 0.01f ? Mathf.Clamp01(u.ArrayLiveUsedTb / effU) : 0f;
                bool rackOff = m.Rack != null && (!m.Rack.IsOnline || m.Rack.IsHalted);
                bool inMaint = u.IsDraining || u.IsInMaintenance;
                bool isSel = _selectedStorageRefId == u.ReferenceId;

                Vector4 col;
                if (rackOff || u.ArrayHealth == MsrArrayHealth.Offline || u.ArrayIsSanFull || u.FailedDriveCount > 0)
                    col = MsrImGuiStyle.StatusErr;
                else if (u.ArrayHealth == MsrArrayHealth.Rebuilding || u.ArrayRebuildingBayIndex >= 0 || u.IsDraining)
                    col = MsrImGuiStyle.AccentCyan;
                else if (inMaint || u.ArrayHealth == MsrArrayHealth.Degraded || fill >= MsrStorageArrayMath.ZfsCowOptimalCeilingFrac || u.WarnDriveCount > 0)
                    col = MsrImGuiStyle.StatusWarn;
                else if (u.SsdCount == 0)
                    col = MsrImGuiStyle.TextMuted;
                else
                    col = MsrImGuiStyle.StatusOk;

                Vector2 cMin = new Vector2(start.x + i * (chipW + gap), start.y + yOff);
                Vector2 cMax = new Vector2(cMin.x + chipW, cMin.y + chipH);

                // Background well + bottom-up fill proportional to VDEV fullness (wordless mini-tank!)
                dl.AddRectFilled(cMin, cMax, MsrImGuiStyle.WithAlpha(col, inMaint ? 0.14f : 0.24f), 2f);
                if (!inMaint && u.SsdCount > 0)
                {
                    float fillH = Mathf.Max(3f, Mathf.Round((chipH - 2f) * Mathf.Max(0.22f, fill)));
                    dl.AddRectFilled(
                        new Vector2(cMin.x + 1f, cMax.y - 1f - fillH),
                        new Vector2(cMax.x - 1f, cMax.y - 1f),
                        MsrImGuiStyle.WithAlpha(col, 0.92f),
                        1f);
                }
                dl.AddRect(
                    cMin,
                    cMax,
                    isSel ? MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary) : MsrImGuiStyle.WithAlpha(col, inMaint ? 0.70f : 0.95f),
                    2f,
                    0,
                    isSel ? 1.8f : 1.0f);

                ImGui.SetCursorScreenPos(cMin);
                ImGui.InvisibleButton($"##vdevchip_{u.ReferenceId}", new Vector2(chipW, chipH));
                if (ImGui.IsItemHovered())
                {
                    int memCnt = u.ArrayMemberCount > 0 ? u.ArrayMemberCount : u.HealthySsdCount;
                    string stWord = ResolveArrayRowStatus(m.Rack, u).text;
                    MsrImGuiWidgets.SetHoverHint(
                        $"VDEV '{u.DisplayName}' ({stWord}) · {MsrStorageArrayMath.FormatRaidGeometryShort(u.ArrayMode, memCnt)} · {u.ArrayLiveUsedTb:F1}/{effU:F0} TB ({fill * 100f:F0}%) · {u.ArrayLiveIoGbps:F1} GB/s — Click to inspect 8-disk VDEV.",
                        MsrHintTone.Info,
                        "VDEV");
                }
                if (ImGui.IsItemClicked(ImGuiMouseButton.Left))
                    clickedRefId = u.ReferenceId;
            }

            ImGui.SetCursorScreenPos(start);
            ImGui.Dummy(new Vector2(MeasurePoolVdevChiclets(bucket), MsrImGuiWidgets.FrameHeight));
            return clickedRefId;
        }

        private static bool GaugeTextFits(string left, string right, float width)
        {
            return ImGui.CalcTextSize(left).x + ImGui.CalcTextSize(right).x + 8f <= width;
        }

        /// <summary>Returns true while hovered, so the caller only builds the hint text then.</summary>
        private static bool DrawPoolHeaderGauge(
            string id,
            Vector2 pos,
            float width,
            string leftLabel,
            string rightText,
            float liveFrac,
            float resFrac,
            float kneeFrac,
            Vector4 fillCol,
            bool overReserved,
            float projDrainFrac,
            bool projOverflow,
            Vector4? leftLabelCol = null,
            Vector4? rightTextCol = null)
        {
            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            float lh = MsrImGuiWidgets.LineHeight;
            float rightW = ImGui.CalcTextSize(rightText).x;
            float leftBudget = Mathf.Max(40f, width - rightW - 8f);
            string leftShown = MsrImGuiWidgets.TruncateToWidth(leftLabel, leftBudget);

            dl.AddText(pos, MsrImGuiStyle.ToU32(leftLabelCol ?? MsrImGuiStyle.TextMuted), leftShown);
            Vector4 rightCol = rightTextCol ?? (projOverflow ? MsrImGuiStyle.StatusErr
                             : projDrainFrac >= 0f ? MsrImGuiStyle.StatusWarn
                             : MsrImGuiStyle.TextPrimary);
            dl.AddText(new Vector2(pos.x + Mathf.Max(0f, width - rightW), pos.y), MsrImGuiStyle.ToU32(rightCol), rightText);

            const float barH = 7f;
            Vector2 barMin = new Vector2(pos.x, pos.y + lh + 2f);
            DrawZfsDualKneeTrack(dl, barMin, width, barH, liveFrac, resFrac, kneeFrac, fillCol, overReserved, projDrainFrac, projOverflow);

            Vector2 prev = ImGui.GetCursorScreenPos();
            ImGui.SetCursorScreenPos(pos);
            ImGui.InvisibleButton(id, new Vector2(width, lh + 3f + barH));
            bool hovered = ImGui.IsItemHovered();
            ImGui.SetCursorScreenPos(prev);
            return hovered;
        }

        private static void DrawZfsDualKneeTrack(
            ImDrawListPtr dl,
            Vector2 barMin,
            float width,
            float height,
            float liveFrac,
            float resFrac,
            float kneeFrac,
            Vector4 fillCol,
            bool overReserved,
            float projDrainFrac = -1f,
            bool projOverflow = false)
        {
            Vector2 barMax = new Vector2(barMin.x + width, barMin.y + height);
            dl.AddRectFilled(barMin, barMax, MsrImGuiStyle.WithAlpha(MsrImGuiStyle.BorderSubtle, 0.55f), 2f);

            // Layer 1 (Back): Reserved / Committed ZVOL Quota ghost bar
            float clampedRes = Mathf.Clamp01(resFrac);
            if (clampedRes > 0.005f)
            {
                Vector4 ghostCol = overReserved ? MsrImGuiStyle.StatusWarn : fillCol;
                dl.AddRectFilled(
                    barMin,
                    new Vector2(barMin.x + width * clampedRes, barMax.y),
                    MsrImGuiStyle.WithAlpha(ghostCol, overReserved ? 0.38f : 0.26f),
                    2f);
            }

            // Layer 2 (Middle): Hover Drain Projection ghost delta (shows exact post-drain squeeze before clicking!)
            if (projDrainFrac > liveFrac + 0.005f)
            {
                float pClamped = Mathf.Clamp01(projDrainFrac);
                float pulse = 0.45f + 0.25f * Mathf.Sin(MsrUiRuntime.UnscaledTime * 7.5f);
                Vector4 projCol = (projOverflow || pClamped >= MsrStorageArrayMath.ZfsCowWarnCeilingFrac)
                    ? MsrImGuiStyle.StatusErr
                    : MsrImGuiStyle.StatusWarn;
                dl.AddRectFilled(
                    new Vector2(barMin.x + width * Mathf.Clamp01(liveFrac), barMin.y),
                    new Vector2(barMin.x + width * pClamped, barMax.y),
                    MsrImGuiStyle.WithAlpha(projCol, pulse),
                    2f);
            }

            // Layer 3 (Front): Solid Live Written / Live I/O fill
            float clampedLive = Mathf.Clamp01(liveFrac);
            if (clampedLive > 0.003f)
            {
                dl.AddRectFilled(
                    barMin,
                    new Vector2(barMin.x + Mathf.Max(2f, width * clampedLive), barMax.y),
                    MsrImGuiStyle.ToU32(fillCol),
                    2f);
            }

            // Over-Reservation end-cap indicator on right edge (wordless "over-promised!" cue)
            if (overReserved || projOverflow)
            {
                Vector4 capCol = projOverflow ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn;
                dl.AddRectFilled(
                    new Vector2(barMax.x - 5f, barMin.y - 1f),
                    new Vector2(barMax.x, barMax.y + 1f),
                    MsrImGuiStyle.ToU32(capCol),
                    1f);
            }

            // Knee Tick Mark (80% ZFS CoW safe ceiling or 75% I/O zero-lag knee)
            if (kneeFrac > 0.05f && kneeFrac < 0.99f && width >= 48f)
            {
                float kx = Mathf.Round(barMin.x + width * kneeFrac);
                uint tickCol = clampedLive >= kneeFrac
                    ? MsrImGuiStyle.ToU32(MsrImGuiStyle.StatusWarn)
                    : MsrImGuiStyle.WithAlpha(MsrImGuiStyle.TextPrimary, 0.65f);
                dl.AddLine(
                    new Vector2(kx, barMin.y - 1.5f),
                    new Vector2(kx, barMax.y + 1.5f),
                    tickCol,
                    2.0f);
            }
        }

        private void ComputeHoveredDrainProjection(PoolBucket bucket, out float remainingActiveUsableTb, out bool anyTargetInThisPool)
        {
            remainingActiveUsableTb = bucket.ActiveOnlyUsableTb;
            anyTargetInThisPool = false;

            if (_prevHoveredRowDrainRefId == 0L && !_prevHoveredBatchDrain)
                return;

            bool checkChecked = _prevHoveredBatchDrain && _selectedBatchIds.Count > 0;
            bool isHaPool = bucket.RedundancyMode != MsrStoragePoolRedundancyMode.SingleHostOpenZfs;
            float sumSurvTb = 0f, max1Surv = 0f, max2Surv = 0f;
            int cntSurv = 0;

            for (int i = 0; i < bucket.AllPoolMembers.Count; i++)
            {
                MsrGroupMemberSnapshot m = bucket.AllPoolMembers[i];
                MsrUnitSnapshot u = m.Unit;
                if (u.IsDraining || u.IsInMaintenance) continue;
                if (m.Rack != null && (!m.Rack.IsOnline || m.Rack.IsHalted)) continue;
                bool isFmt = u.ArrayRebuildingBayIndex == MsrStorageArrayState.VdevFormatInitIndex;
                if (u.ArrayHealth == MsrArrayHealth.Offline || u.ArrayHealth == MsrArrayHealth.Empty || isFmt) continue;

                bool wouldDrain = false;
                if (_prevHoveredRowDrainRefId != 0L && u.ReferenceId == _prevHoveredRowDrainRefId)
                {
                    wouldDrain = true;
                }
                else if (_prevHoveredBatchDrain)
                {
                    if (checkChecked)
                        wouldDrain = _selectedBatchIds.Contains(u.ReferenceId);
                    else
                        wouldDrain = _filteredMembers.Contains(m);
                }

                float effUsable = u.ArrayUsableTb > 0.01f ? u.ArrayUsableTb : u.Specs.StorageTb;
                if (wouldDrain)
                {
                    if (!isHaPool)
                        remainingActiveUsableTb = Mathf.Max(0f, remainingActiveUsableTb - effUsable);
                    anyTargetInThisPool = true;
                }
                else if (isHaPool && effUsable > 0.001f)
                {
                    cntSurv++;
                    sumSurvTb += effUsable;
                    if (effUsable >= max1Surv) { max2Surv = max1Surv; max1Surv = effUsable; }
                    else if (effUsable > max2Surv) max2Surv = effUsable;
                }
            }

            if (isHaPool && anyTargetInThisPool)
            {
                remainingActiveUsableTb = MsrStorageHaMirrorMath.ComputePoolEffectiveUsableTb(
                    sumSurvTb, max1Surv, max2Surv, cntSurv, bucket.RedundancyMode);
            }
        }

        private static string FormatZvolMoveStatus(PoolZvolRow zv, bool withTarget)
        {
            return withTarget && !string.IsNullOrEmpty(zv.MovingToPoolDisplay)
                ? $"-> {zv.MovingToPoolDisplay} {zv.MoveProgress01 * 100f:F0}%"
                : $"MOVING {zv.MoveProgress01 * 100f:F0}%";
        }

        // =====================================================================
        // STAGE 2 INCOMING REPLICAS TABLE (BACKUP TARGET POOLS)
        // =====================================================================
        private void DrawPoolIncomingReplicasSection(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            MsrGroupSnapshot grp,
            PoolBucket targetBucket,
            int targetPoolIdx,
            ref MsrTimedBanner feedback)
        {
            if (targetBucket.IncomingReplicaSources.Count == 0) return;
            ImGui.Spacing();

            bool anyFailover = false;
            for (int i = 0; i < targetBucket.IncomingReplicaSources.Count; i++)
            {
                PoolBucket src = targetBucket.IncomingReplicaSources[i];
                if ((src.HasAwaitingReplicaFailover || src.HasOfflineVdev) &&
                    MsrStorageHaMirrorMath.CanInterceptStage2DataLoss(src.ReplicationState))
                {
                    anyFailover = true;
                    break;
                }
            }

            float colRsvW = Mathf.Ceil(Mathf.Max(ImGui.CalcTextSize("Reserved").x, ImGui.CalcTextSize("999.9 TB").x) + 14f);
            float colPolW = Mathf.Ceil(Mathf.Max(ImGui.CalcTextSize("Failover").x, ImGui.CalcTextSize("Auto-FO (12s)").x) + 14f);
            float colActW = Mathf.Ceil(Mathf.Max(
                anyFailover ? MsrImGuiWidgets.MeasureButtonWidth("Failover Here (~4s)") : 0f,
                MsrImGuiWidgets.MeasureButtonWidth("Configure")) + 12f);

            _replInCols[0] = MsrTableColumn.Stretch($"Incoming ZFS Replicas ({targetBucket.IncomingReplicaSources.Count})", 1.15f);
            _replInCols[1] = MsrTableColumn.Stretch("Snapshot Status", 1.35f);
            _replInCols[2] = MsrTableColumn.Fixed("Reserved", colRsvW);
            _replInCols[3] = MsrTableColumn.Fixed("Failover", colPolW);
            _replInCols[4] = MsrTableColumn.Actions(colActW, "##repinact");

            if (!MsrKit.BeginDataTable($"##MsrVePoolReplInTbl_{grp.GroupName}_{targetPoolIdx}", _replInCols, 5, alignToFrame: true))
                return;

            float rowH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 6f);
            for (int i = 0; i < targetBucket.IncomingReplicaSources.Count; i++)
            {
                PoolBucket src = targetBucket.IncomingReplicaSources[i];
                MsrZpoolReplicationState rs = src.ReplicationState;
                bool canPromote = (src.HasAwaitingReplicaFailover || src.HasOfflineVdev) &&
                                  MsrStorageHaMirrorMath.CanInterceptStage2DataLoss(rs);

                MsrKit.DataRow(i + 9500, minHeight: rowH);

                // Col 0: Primary pool name
                ImGui.TableNextColumn();
                MsrKit.CellAlignText();
                MsrImGuiWidgets.TextEllipsis(
                    canPromote ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.AccentViolet,
                    $"{src.DisplayName}  ->",
                    Mathf.Max(60f, ImGui.GetContentRegionAvail().x));

                // Col 1: Snapshot Status
                if (canPromote)
                {
                    MsrKit.CellStatusCol(
                        $"PRIMARY OFFLINE · SNAP {rs.SecondsSinceLastSnapshot:F0}s OLD",
                        MsrImGuiStyle.StatusErr,
                        $"Primary '{src.DisplayName}' failed! Local snapshot is valid — click 'Failover Here (~4s)' to promote '{targetBucket.DisplayName}'.");
                }
                else if (rs != null && rs.IsSeeding)
                {
                    string rateTxt = rs.LastReplRateGBps > 0.01f ? $" · {rs.LastReplRateGBps:F1} GB/s" : string.Empty;
                    MsrKit.CellStatusCol(
                        $"SEEDING {rs.SeedFraction * 100f:F0}%{rateTxt}",
                        MsrImGuiStyle.AccentCyan,
                        $"Initial ZFS seed streaming {rs.SeedDoneGb / 1000f:F1}/{rs.SeedTotalGb / 1000f:F1} TB into '{targetBucket.DisplayName}'.");
                }
                else if (rs != null && rs.IsPausedStale)
                {
                    int mins = Math.Max(1, Mathf.RoundToInt(rs.SecondsSinceLastSnapshot / 60f));
                    MsrKit.CellStatusCol(
                        $"STALE ({mins}m ago)",
                        MsrImGuiStyle.StatusWarn,
                        $"Target '{targetBucket.DisplayName}' is >= 95% full or offline — replication paused.");
                }
                else if (rs != null && rs.HasValidSnapshot)
                {
                    if (rs.IsSendingIncremental)
                    {
                        string pctTxt = rs.SnapshotSendTotalGb > 0.01f ? $" {rs.SnapshotSendFraction * 100f:F0}%" : string.Empty;
                        string rateTxt = rs.LastReplRateGBps > 0.01f ? $" · {rs.LastReplRateGBps:F1} GB/s" : string.Empty;
                        MsrKit.CellStatusCol(
                            $"SYNCING{pctTxt}{rateTxt}",
                            MsrImGuiStyle.AccentCyan,
                            $"Receiving incremental ZFS snapshot from '{src.DisplayName}' ({rs.SnapshotSendRemainingGb:F0} GB left).");
                    }
                    else if (rs.SecondsSinceLastSnapshot > src.SnapshotRpoSeconds + 15f)
                    {
                        MsrKit.CellStatusCol(
                            $"LAGGING · {rs.SecondsSinceLastSnapshot:F0}s / {src.SnapshotRpoSeconds}s",
                            MsrImGuiStyle.StatusWarn,
                            $"Snapshot from '{src.DisplayName}' is overdue past {src.SnapshotRpoSeconds}s RPO (waiting on LAN or target spare I/O headroom).");
                    }
                    else
                    {
                        MsrKit.CellStatusCol(
                            $"SYNCED · {rs.SecondsSinceLastSnapshot:F0}s ago (RPO {src.SnapshotRpoSeconds}s)",
                            MsrImGuiStyle.StatusOk,
                            $"Incremental snapshots from '{src.DisplayName}' are current (every {src.SnapshotRpoSeconds}s).");
                    }
                }
                else
                {
                    MsrKit.CellStatusCol($"ARMED (RPO {src.SnapshotRpoSeconds}s)", MsrImGuiStyle.TextMuted);
                }

                // Col 2: Reserved snapshot TB
                float rsvTb = rs != null ? rs.ReservedReplicaTb : 0f;
                MsrKit.CellText(
                    rsvTb > 0.01f ? MsrHardwareSpecs.FormatStorageTb(rsvTb) : "0 TB",
                    rsvTb > 0.01f ? MsrImGuiStyle.AccentViolet : MsrImGuiStyle.TextMuted);

                // Col 3: Failover policy
                MsrKit.CellText(
                    src.AutoFailoverEnabled ? "Auto-FO (12s)" : "Manual (~4s)",
                    src.AutoFailoverEnabled ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.TextMuted);

                // Col 4: Action (Failover Here or Configure)
                ImGui.TableNextColumn();
                if (canPromote && !ctx.ViewOnly)
                {
                    if (MsrImGuiWidgets.Button($"Failover Here (~4s)##RepInFo_{i}", MsrImGuiStyle.ToneOrange))
                    {
                        DispatchStoragePoolOp(
                            ctx, snap, anchorRack, grp.GroupName,
                            MsrStoragePoolOp.FailoverToReplica,
                            src.PoolKey,
                            src.VdevMode,
                            null, 0,
                            $"Failover initiated: promoting '{targetBucket.DisplayName}' for '{src.DisplayName}' (~4s RTO).",
                            MsrImGuiStyle.AccentCyan,
                            ref feedback);
                    }
                }
                else if (!ctx.ViewOnly)
                {
                    if (MsrImGuiWidgets.Button($"Configure##RepInCfg_{i}", MsrImGuiStyle.ToneDark))
                    {
                        ctx.ZpoolReplicationPopup.Open(snap, grp.GroupName, src.PoolKey, (msg, col) =>
                        {
                            _pendingCreatedToast = msg;
                            _pendingToastCol = col;
                        });
                    }
                }

                MsrKit.EndDataRow();
            }

            MsrKit.EndDataTable();
        }

        // =====================================================================
        // POOL-LEVEL ZVOL DATASETS TABLE (1 Whole ZVOL Row per Contract / R&D!)
        // =====================================================================
        private void DrawPoolZvolsSection(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            MsrGroupSnapshot grp,
            PoolBucket bucket,
            int poolIdx,
            ref MsrTimedBanner feedback)
        {
            ImGui.Spacing();
            bool hasOtherPools = _totalDefinedPoolCount > 1;
            float colStripeW = Mathf.Ceil(Mathf.Max(ImGui.CalcTextSize("Stripe").x, ImGui.CalcTextSize("24 VDEVs").x) + 18f);
            float colStW = MsrKit.MeasureCellStatus("NEEDS RESYNC") + 8f;
            float colStMaxW = Mathf.Max(colStW, ImGui.GetContentRegionAvail().x * 0.24f);
            for (int i = 0; i < bucket.Zvols.Count; i++)
            {
                if (bucket.Zvols[i].NeedsResync || !bucket.Zvols[i].IsMoving) continue;
                float w = MsrKit.MeasureCellStatus(FormatZvolMoveStatus(bucket.Zvols[i], withTarget: true)) + 8f;
                if (w > colStW && w <= colStMaxW) colStW = w;
            }
            bool anyResync = false;
            bool anyFailover = false;
            for (int i = 0; i < bucket.Zvols.Count; i++)
            {
                if (bucket.Zvols[i].AwaitingReplicaFailover && !bucket.Zvols[i].IsRdDataset) anyFailover = true;
                else if (bucket.Zvols[i].NeedsResync && !bucket.Zvols[i].IsRdDataset) anyResync = true;
            }
            float colActW = Mathf.Ceil(Mathf.Max(
                anyFailover ? MsrImGuiWidgets.MeasureButtonWidth("Failover (~4s)") : 0f,
                Mathf.Max(
                    anyResync ? MsrImGuiWidgets.MeasureButtonWidth("Resync from WAN") : 0f,
                    MsrImGuiWidgets.MeasureButtonWidth("Send to..."))) + 12f);

            // Narrow: short meter text in a fixed column, the rest goes to the workload name
            bool narrow = ImGui.GetContentRegionAvail().x < 960f;
            _zvolCols[0] = MsrTableColumn.Stretch($"ZVOLs ({bucket.Zvols.Count})", 1.40f);
            _zvolCols[1] = narrow
                ? MsrTableColumn.Fixed("Written", Mathf.Ceil(ImGui.CalcTextSize("99.9/99.9T").x) + 4f)
                : MsrTableColumn.Stretch("Written / Quota", 1.05f);
            _zvolCols[2] = MsrTableColumn.Fixed("Stripe", colStripeW);
            _zvolCols[3] = MsrTableColumn.Status(colStW);
            _zvolCols[4] = MsrTableColumn.Actions(colActW, "##zvactions");

            if (!MsrKit.BeginDataTable($"##MsrVePoolZvolTbl_{grp.GroupName}_{poolIdx}", _zvolCols, 5, alignToFrame: true))
                return;

            float rowH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 6f);
            for (int i = 0; i < bucket.Zvols.Count; i++)
            {
                PoolZvolRow zv = bucket.Zvols[i];
                MsrKit.DataRow(i + 8000, minHeight: rowH);

                // Col 0: Whole ZVOL Dataset link
                Vector4 linkCol = zv.IsRdDataset ? MsrImGuiStyle.AccentViolet : MsrImGuiStyle.TextPrimary;
                string splitAcrossPoolsNote = zv.ShareInThisPool < 0.99f
                    ? $" ({zv.ShareInThisPool * 100f:F0}% here)"
                    : string.Empty;
                string linkHint = zv.IsRdDataset
                    ? "Open Research tab."
                    : "Inspect this workload in Active Contracts.";
                if (MsrKit.CellLinkCol($"{zv.Label}{splitAcrossPoolsNote}", linkCol, linkHint, zv.IsRdDataset ? "DATASET" : "ZVOL"))
                {
                    if (zv.IsRdDataset)
                    {
                        ctx.SwitchTab(MsrConsoleTabId.Research);
                    }
                    else
                    {
                        ctx.SelectedContractId = zv.ContractId;
                        ctx.OpenContracts(MsrContractsSubTab.Active);
                    }
                }

                // Col 1: Written / ZVOL Quota meter
                ImGui.TableNextColumn();
                MsrKit.CellAlignToFrame(MsrKit.CellMeterHeight);
                float qFrac = zv.QuotaTb > 0.01f ? Mathf.Clamp01(zv.WrittenTb / zv.QuotaTb) : 0f;
                Vector4 zCol = zv.NeedsResync ? MsrImGuiStyle.StatusErr
                             : MsrImGuiStyle.AccentCyan;
                if (DrawCellDualKneeMeter(
                    qFrac,
                    1.0f,
                    0f,
                    narrow
                        ? $"{zv.WrittenTb:0.#}/{zv.QuotaTb:0.#}T"
                        : $"{MsrHardwareSpecs.FormatStorageTb(zv.WrittenTb)} / {MsrHardwareSpecs.FormatStorageTb(zv.QuotaTb)}",
                    zCol,
                    overReserved: false))
                    MsrImGuiWidgets.SetHoverHint(
                        $"Written {MsrHardwareSpecs.FormatStorageTb(zv.WrittenTb)} of its {MsrHardwareSpecs.FormatStorageTb(zv.QuotaTb)} quota",
                        MsrHintTone.Metric, "ZVOL");

                // Col 2: Dynamic stripe VDEV count
                MsrKit.CellMuted($"{zv.StripedVdevCount} VDEV{(zv.StripedVdevCount == 1 ? "" : "s")}");

                // Col 3: Status
                if (zv.AwaitingReplicaFailover)
                    MsrKit.CellStatusCol("REPLICA READY", MsrImGuiStyle.AccentCyan, "Primary zpool lost, but a fresh local ZFS Replica snapshot is ready! Click 'Failover (~4s)' to promote with zero WAN Resync and no breach.");
                else if (zv.NeedsResync)
                    MsrKit.CellStatusCol("NEEDS RESYNC", MsrImGuiStyle.StatusErr, "Backing VDEV faulted. Replace the failed SSDs, then click 'Resync from WAN'.");
                else if (zv.IsMoving)
                {
                    string mvLabel = FormatZvolMoveStatus(zv, withTarget: true);
                    if (MsrKit.MeasureCellStatus(mvLabel) > colStW)
                        mvLabel = FormatZvolMoveStatus(zv, withTarget: false); // target pool stays in the hint
                    MsrKit.CellStatusCol(mvLabel, MsrImGuiStyle.AccentCyan);
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint(
                            !string.IsNullOrEmpty(zv.MovingToPoolDisplay)
                                ? $"zfs send/recv to '{zv.MovingToPoolDisplay}' at {zv.MoveRateGBps:F2} GB/s. The workload stays online."
                                : zv.MoveRateGBps > 0.01f
                                    ? $"Rebalancing ZVOL stripes across VDEVs at {zv.MoveRateGBps:F2} GB/s. The workload stays online."
                                    : "Queued to rebalance ZVOL stripes across VDEVs.",
                            MsrHintTone.Info, "MIGRATING");
                }
                else if (zv.IsQuiesced)
                    MsrKit.CellStatusCol("QUIESCED", MsrImGuiStyle.StatusWarn, "Dataset quiesced while its sole backing VDEV is offline for maintenance. No SLA crash penalty.");
                else if (zv.IsCompacting || zv.WorkloadPhase == MsrWorkloadPhase.Housekeeping)
                    MsrKit.CellStatusCol("COMPACTING", MsrImGuiStyle.AccentCyan, "Reclaiming fragmented ZVOL space & trimming old logs (temporary I/O burst).");
                else if (!zv.IsRdDataset)
                {
                    string phaseBadge = MsrWorkloadDirector.GetZvolPhaseBadge(zv.WorkloadPhase);
                    Vector4 phaseCol = zv.WorkloadPhase == MsrWorkloadPhase.ReadScan ? MsrImGuiStyle.GetTierVec(4)
                                     : (zv.WorkloadPhase == MsrWorkloadPhase.WriteIngest || zv.WorkloadPhase == MsrWorkloadPhase.Checkpoint) ? MsrImGuiStyle.AccentCyan
                                     : MsrImGuiStyle.StatusOk;
                    MsrKit.CellStatusCol(phaseBadge, phaseCol, MsrWorkloadDirector.GetLiveActivityLabel(zv.HostingPath, zv.WorkloadPhase));
                }
                else
                    MsrKit.CellStatusCol("ONLINE", MsrImGuiStyle.StatusOk);

                // Col 4: Failover, Resync, or Move ZVOL to another zpool
                ImGui.TableNextColumn();
                if (zv.AwaitingReplicaFailover && !zv.IsRdDataset)
                {
                    if (ctx.ViewOnly) ImGui.BeginDisabled(true);
                    if (MsrImGuiWidgets.Button("Failover (~4s)##ZvFailover", MsrImGuiStyle.ToneOrange) && !ctx.ViewOnly)
                    {
                        DispatchStoragePoolOp(
                            ctx, snap, anchorRack, grp.GroupName,
                            MsrStoragePoolOp.FailoverToReplica,
                            bucket.PoolKey,
                            bucket.VdevMode,
                            null, 0,
                            $"Failover initiated for '{bucket.DisplayName}' (~4s RTO).",
                            MsrImGuiStyle.AccentCyan,
                            ref feedback);
                    }
                    if (ctx.ViewOnly) ImGui.EndDisabled();
                }
                else if (zv.NeedsResync && !zv.IsRdDataset)
                {
                    if (ctx.ViewOnly) ImGui.BeginDisabled(true);
                    if (MsrImGuiWidgets.Button("Resync from WAN##ZvResync", MsrImGuiStyle.ToneOrange) && !ctx.ViewOnly)
                    {
                        ResyncZvolFromWan(ctx, zv.ContractId, zv.Label, ref feedback);
                    }
                    if (ctx.ViewOnly) ImGui.EndDisabled();
                }
                else if (!zv.IsMoving && hasOtherPools && !ctx.ViewOnly)
                {
                    MsrStoragePoolOp moveOp = zv.IsRdDataset ? MsrStoragePoolOp.SetRdPool : MsrStoragePoolOp.SetContractPool;
                    ImGui.SetNextItemWidth(-1f);
                    if (ImGui.BeginCombo("##MoveZvolPool", "Send to...", ImGuiComboFlags.NoArrowButton))
                    {
                        bool isAuto = string.IsNullOrEmpty(zv.PreferredPool);
                        if (ImGui.Selectable("Auto (zpool with most room)##zvp_auto", isAuto) && !isAuto)
                        {
                            DispatchStoragePoolOp(
                                ctx, snap, anchorRack, grp.GroupName,
                                moveOp,
                                "Auto",
                                bucket.VdevMode,
                                null,
                                zv.ContractId,
                                $"Set '{zv.Label}' to Auto zpool selection.",
                                MsrImGuiStyle.AccentCyan,
                                ref feedback);
                        }

                        bool inDefNow = bucket.IsDefaultPool && zv.ShareInThisPool >= 0.99f;
                        if (!inDefNow && ImGui.Selectable($"{MsrStorageArrayMath.DefaultPoolLabel}##zvp_def", false))
                        {
                            DispatchStoragePoolOp(
                                ctx, snap, anchorRack, grp.GroupName,
                                moveOp,
                                "Default",
                                bucket.VdevMode,
                                null,
                                zv.ContractId,
                                $"Migrating '{zv.Label}' -> {MsrStorageArrayMath.DefaultPoolLabel}.",
                                MsrImGuiStyle.AccentCyan,
                                ref feedback);
                        }

                        for (int pi = 0; pi < _knownCustomPools.Count; pi++)
                        {
                            string cPool = _knownCustomPools[pi];
                            bool alreadyAllHere = !bucket.IsDefaultPool &&
                                                  string.Equals(bucket.PoolKey, cPool, StringComparison.OrdinalIgnoreCase) &&
                                                  zv.ShareInThisPool >= 0.99f;
                            if (alreadyAllHere) continue;
                            if (ImGui.Selectable($"{cPool}##zvp_c_{pi}", false))
                            {
                                DispatchStoragePoolOp(
                                    ctx, snap, anchorRack, grp.GroupName,
                                    moveOp,
                                    cPool,
                                    bucket.VdevMode,
                                    null,
                                    zv.ContractId,
                                    $"Migrating '{zv.Label}' -> ZFS Pool '{cPool}'.",
                                    MsrImGuiStyle.AccentCyan,
                                    ref feedback);
                            }
                        }
                        ImGui.EndCombo();
                    }
                }
                else
                {
                    MsrKit.CellAlignText();
                    MsrImGuiWidgets.TextColored(
                        zv.IsMoving ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.TextMuted,
                        zv.IsMoving ? $"{zv.MoveRateGBps:F1} GB/s" : "—");
                }

                MsrKit.EndDataRow();
            }

            MsrKit.EndDataTable();
        }

        // =====================================================================
        // BY RACK VIEW (with 1-Click 'Pool Rack' Full-Rack ZFS Pool Builder)
        // =====================================================================
        private bool DrawByRackGroups(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            MsrGroupSnapshot grp,
            float thin,
            ref MsrTimedBanner feedback)
        {
            bool drewDrawer = false;
            float sp = ImGui.GetStyle().ItemSpacing.x;
            float inspectW = MsrImGuiWidgets.MeasureButtonWidth("Inspect");
            float poolRackW = MsrImGuiWidgets.MeasureButtonWidth("Pool Rack");
            float hdrH = Mathf.Max(MsrImGuiWidgets.FrameHeight, Mathf.Ceil(MsrImGuiWidgets.LineHeight + 10f));

            for (int b = 0; b < _rackBuckets.Count; b++)
            {
                RackBucket bucket = _rackBuckets[b];
                MsrRackSnapshot rack = bucket.Rack;
                long rackId = rack.ReferenceId;
                bool isCollapsed = _collapsedRackIds.Contains(rackId);

                string rackPoolName = MsrStorageArrayMath.SanitizePoolName(rack.DisplayName);
                if (string.IsNullOrEmpty(rackPoolName))
                    rackPoolName = $"ZPOOL-RK{b + 1:00}";

                bool allInRackPool = bucket.Members.Count > 0;
                int rackSsdCount = 0;
                int rackEmptyToMove = 0;
                int rackDrainToMove = 0;
                int rackBlockedByData = 0;
                for (int mi = 0; mi < bucket.Members.Count; mi++)
                {
                    MsrUnitSnapshot mu = bucket.Members[mi].Unit;
                    rackSsdCount += mu.SsdCount;
                    if (!string.Equals(MsrStorageArrayMath.SanitizePoolName(mu.ArrayPoolName), rackPoolName, StringComparison.OrdinalIgnoreCase))
                    {
                        allInRackPool = false;
                        if (!HasVdevHostedData(mu)) rackEmptyToMove++;
                        else if (CanDrainVdevIntoOwnPool(mu, out _, out _)) rackDrainToMove++;
                        else rackBlockedByData++;
                    }
                }

                bool showPoolRackBtn = !ctx.ViewOnly && bucket.Members.Count >= 1;
                float rightW = inspectW + (showPoolRackBtn ? sp + poolRackW : 0f);

                (string rst, Vector4 rcol) = MsrConsoleFormatters.GetRackStatus(rack);
                float hdrW = Mathf.Max(160f, ImGui.GetContentRegionAvail().x - rightW - sp);
                string tb = $"{MsrHardwareSpecs.FormatStorageTb(bucket.LiveTb)} / {MsrHardwareSpecs.FormatStorageTb(bucket.UsableTb)}";
                string shelves = $"{bucket.Members.Count} VDEV{(bucket.Members.Count == 1 ? "" : "s")}";
                string rackPwr = MsrStorageFaultDomain.FormatPowerFeedShort(rack.PowerFeedIndex);
                string summary = $"{rst}  ·  {rackPwr}  ·  {shelves}  ·  {rackSsdCount} SSDs  ·  {tb}  ·  Res {MsrHardwareSpecs.FormatStorageTb(bucket.ReservedTb)}  ·  {rack.ChassisTempC:F0}°C";
                float sumBudgetW = hdrW - ImGui.CalcTextSize(rack.DisplayName).x - 72f;
                if (ImGui.CalcTextSize(summary).x > sumBudgetW) summary = $"{rst}  ·  {rackPwr}  ·  {shelves}  ·  {tb}  ·  {rack.ChassisTempC:F0}°C";
                if (ImGui.CalcTextSize(summary).x > sumBudgetW) summary = $"{rst}  ·  {rackPwr}  ·  {tb}";
                int swatch = MsrPaintColors.IsCustomPainted(rack.PaintColorIndex) ? rack.PaintColorIndex : -1;

                bool expanded = MsrImGuiWidgets.CollapsibleGroupHeader(
                    $"vestorrk_{grp.GroupName}_{rackId}",
                    rack.DisplayName,
                    summary,
                    rcol,
                    ref isCollapsed,
                    highlightWhenCollapsed: bucket.HasAlert,
                    widthOverride: hdrW,
                    heightOverride: hdrH,
                    swatchColorIndex: swatch);

                if (isCollapsed) _collapsedRackIds.Add(rackId);
                else _collapsedRackIds.Remove(rackId);

                if (showPoolRackBtn)
                {
                    ImGui.SameLine(0f, sp);
                    string prLbl = allInRackPool ? $"In zpool##vespr_{rackId}" : $"Pool Rack##vespr_{rackId}";
                    int rackMovable = rackEmptyToMove + rackDrainToMove;
                    bool disablePoolRack = allInRackPool || rackMovable == 0;
                    if (disablePoolRack) ImGui.BeginDisabled(true);
                    if (ctx.ControlButton(prLbl, MsrImGuiStyle.ToneDark, minWidth: poolRackW, fixedHeight: hdrH) && !disablePoolRack)
                    {
                        _batchRefIdScratch.Clear();
                        for (int mi = 0; mi < bucket.Members.Count; mi++)
                        {
                            MsrUnitSnapshot mu = bucket.Members[mi].Unit;
                            if (string.Equals(MsrStorageArrayMath.SanitizePoolName(mu.ArrayPoolName), rackPoolName, StringComparison.OrdinalIgnoreCase))
                                continue;
                            if (!HasVdevHostedData(mu) || CanDrainVdevIntoOwnPool(mu, out _, out _))
                                _batchRefIdScratch.Add(mu.ReferenceId);
                        }
                        MsrRaidMode defTopo = MsrHypervisorEngine.GetStoragePoolVdevMode(snap.ScopeId, grp.GroupName, rackPoolName);
                        MsrStoragePoolOp prOp = rackDrainToMove > 0
                            ? MsrStoragePoolOp.DrainAndMoveServersToPool
                            : MsrStoragePoolOp.AssignServersToPool;
                        string prMsg = rackDrainToMove > 0
                            ? $"Evacuating {_batchRefIdScratch.Count} VDEV(s) on '{rack.DisplayName}', then attaching to '{rackPoolName}'."
                            : $"Attached {_batchRefIdScratch.Count} empty VDEV(s) on '{rack.DisplayName}' to zpool '{rackPoolName}'.";
                        DispatchStoragePoolOp(
                            ctx, snap, anchorRack, grp.GroupName,
                            prOp, rackPoolName, defTopo, _batchRefIdScratch, 0, prMsg, MsrImGuiStyle.StatusOk, ref feedback);
                    }
                    if (disablePoolRack)
                    {
                        ImGui.EndDisabled();
                        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                        {
                            string prDisTip = allInRackPool
                                ? $"All {bucket.Members.Count} VDEV(s) in '{rack.DisplayName}' are enrolled in zpool '{rackPoolName}'."
                                : $"Locked: {rackBlockedByData} VDEV(s) on '{rack.DisplayName}' hold live ZVOL blocks without sibling headroom. Use 'Migrate ZVOLs...' on that zpool first.";
                            MsrImGuiWidgets.SetHoverHint(prDisTip, allInRackPool ? MsrHintTone.Info : MsrHintTone.Warn, "RACK ZPOOL");
                        }
                    }
                    else if (ImGui.IsItemHovered())
                    {
                        string prTip = rackDrainToMove > 0
                            ? $"Group {rackMovable} VDEV(s) on '{rack.DisplayName}' into '{rackPoolName}' ({rackEmptyToMove} immediate, {rackDrainToMove} after evacuation)."
                            : $"Group {rackEmptyToMove} empty 2U VDEV(s) ({rackSsdCount} SSDs · {MsrHardwareSpecs.FormatStorageTb(bucket.UsableTb)}) in '{rack.DisplayName}' into dedicated zpool '{rackPoolName}'.";
                        MsrImGuiWidgets.SetHoverHint(prTip, MsrHintTone.Info, "FULL-RACK ZPOOL");
                    }
                }

                ImGui.SameLine(0f, sp);
                if (MsrImGuiWidgets.Button($"Inspect##vesrk_{rackId}", MsrImGuiStyle.ToneDark, minWidth: inspectW, fixedHeight: hdrH))
                    ctx.InspectRack(rackId, 0L);

                if (expanded)
                {
                    DrawVdevShelvesTable(ctx, anchorRack, grp, thin, bucket.Members, $"rk_{rackId}", hideRackInLabel: true, showPoolTag: _totalDefinedPoolCount > 1, ref feedback);
                    if (_selectedStorageRefId != 0L)
                    {
                        for (int mi = 0; mi < bucket.Members.Count; mi++)
                        {
                            if (bucket.Members[mi].Unit.ReferenceId == _selectedStorageRefId)
                            {
                                ImGui.Spacing();
                                if (_scrollToDrawerPending)
                                {
                                    ImGui.SetScrollHereY(0.25f);
                                    _scrollToDrawerPending = false;
                                }
                                DrawVdevShelfDrawer(ctx, snap, anchorRack, grp, bucket.Members[mi], thin, ref feedback);
                                drewDrawer = true;
                                break;
                            }
                        }
                    }
                    ImGui.Spacing();
                }
            }
            return drewDrawer;
        }

        // =====================================================================
        // 2U VDEV SHELVES TABLE (with Dual-Layer Written+Reserved & 80% CoW Tick)
        // =====================================================================
        private const string SpareTag = "Spare";

        private static float MeasureLayoutTags(MsrUnitSnapshot u)
        {
            return u.ArraySpareBayIndex >= 0 ? MsrKit.MeasureTag(SpareTag) + 6f : 0f;
        }

        private static string FormatGeometryCompact(MsrUnitSnapshot u)
        {
            if (u.SsdCount == 0) return "0/8 SSD";
            int memCnt = u.ArrayMemberCount > 0 ? u.ArrayMemberCount : u.HealthySsdCount;
            return u.ArrayMode == MsrRaidMode.Raid5 ? $"{Math.Max(0, memCnt - 1)}D+1P"
                 : u.ArrayMode == MsrRaidMode.Raid6 ? $"{Math.Max(0, memCnt - 2)}D+2P"
                 : u.ArrayMode == MsrRaidMode.Raid10 ? $"{memCnt / 2}x2M"
                 : $"Stripe {memCnt}D";
        }

        /// <summary>Pool name for table cells: "Default" instead of "Default zpool".</summary>
        private static string ShortPoolName(string poolName)
        {
            return MsrStorageArrayMath.IsDefaultPoolName(poolName) ? "Default" : poolName;
        }

        private void DrawVdevShelvesTable(
            MsrConsoleContext ctx,
            MsrRack12U anchorRack,
            MsrGroupSnapshot grp,
            float thinRatio,
            List<MsrGroupMemberSnapshot> members,
            string tableIdSuffix,
            bool hideRackInLabel,
            bool showPoolTag,
            ref MsrTimedBanner feedback)
        {
            bool showSelectCol = !ctx.ViewOnly;
            float chkW = 26f;
            float stW = MsrKit.MeasureCellStatus("ONLINE") + 6f;
            for (int i = 0; i < members.Count; i++)
            {
                (string stSample, _, _) = ResolveArrayRowStatus(members[i].Rack, members[i].Unit);
                float w = MsrKit.MeasureCellStatus(stSample) + 6f;
                if (w > stW) stW = w;
            }
            float smartW = Mathf.Max(58f, ImGui.CalcTextSize("8 dead").x + 6f);
            float waitW = Mathf.Max(44f, ImGui.CalcTextSize("+99 ms").x + 4f);
            float actW = MsrKit.MeasureRowActionsWidth("Close", "Offline", "...") + 10f;

            int colCount = showSelectCol ? 9 : 8;
            float fixedTotal = (showSelectCol ? chkW : 0f) + stW + smartW + waitW + actW + ImGui.GetStyle().CellPadding.x * 2f * colCount;
            float tableW = ImGui.GetContentRegionAvail().x;
            bool compact = tableW - fixedTotal < 440f;
            if (compact)
            {
                fixedTotal -= actW;
                actW = MsrKit.MeasureRowActionsMenuWidth("...") + 8f;
                fixedTotal += actW;
            }

            // Narrow: the pool header already names the layout, so its column makes room for the shelf name and the meters
            bool showLayout = !compact;
            // Narrow and several pools in one table: the pool name is worth more than the wait, which moves to the I/O hint
            bool showWait = !(compact && showPoolTag);
            if (!showWait) fixedTotal -= waitW + ImGui.GetStyle().CellPadding.x * 2f;
            if (!showLayout) fixedTotal -= ImGui.GetStyle().CellPadding.x * 2f;

            // Shelf names (plus the pool name when several pools share the table) come first, then the layout, then the meters
            float shelfNeedW = 0f;
            float maxLiveTb = 0f, maxUsableTb = 0f, maxLiveIo = 0f, maxIo = 0f;
            float layoutNeedW = showLayout ? ImGui.CalcTextSize("Layout").x : 0f;
            for (int i = 0; i < members.Count; i++)
            {
                MsrUnitSnapshot mu = members[i].Unit;
                float w = ImGui.CalcTextSize(mu.DisplayName).x + 2f +
                          (showPoolTag ? 10f + ImGui.CalcTextSize(ShortPoolName(mu.ArrayPoolName)).x : 0f) +
                          (MsrPaintColors.IsCustomPainted(mu.PaintColorIndex) ? 22f : 0f);
                if (w > shelfNeedW) shelfNeedW = w;
                maxLiveTb = Mathf.Max(maxLiveTb, mu.ArrayLiveUsedTb);
                maxUsableTb = Mathf.Max(maxUsableTb, Mathf.Max(mu.ArrayUsableTb, mu.Specs.StorageTb));
                maxLiveIo = Mathf.Max(maxLiveIo, mu.ArrayLiveIoGbps);
                maxIo = Mathf.Max(maxIo, Mathf.Max(mu.ArrayEffectiveIoGbps, mu.Specs.StorageThroughputGbps));
                if (!showLayout) continue;
                float lw = ImGui.CalcTextSize(FormatGeometryCompact(mu)).x + MeasureLayoutTags(mu) + 6f;
                if (lw > layoutNeedW) layoutNeedW = lw;
            }

            // One text form per column: long or short for every row, judged by the widest values
            float capFullW = ImGui.CalcTextSize($"{maxLiveTb:F1} / {maxUsableTb:F0} TB").x;
            float ioFullW = ImGui.CalcTextSize($"{maxLiveIo:F1} / {maxIo:F1} GB/s").x;

            const float shelfWeight = 0.96f, layoutWeight = 1.42f, capWeight = 1.10f, ioWeight = 1.12f;
            float freeW = tableW - fixedTotal;
            float minMetersW = ImGui.CalcTextSize("60.0/640T").x * 2f; // both meter columns with their short texts
            float weights = shelfWeight + capWeight + ioWeight + (showLayout ? layoutWeight : 0f);
            float shelfFixedW = 0f;
            float layoutFixedW = 0f;
            if (freeW * shelfWeight / weights < shelfNeedW)
            {
                shelfFixedW = Mathf.Ceil(Mathf.Min(shelfNeedW, freeW - layoutNeedW - minMetersW));
                if (shelfFixedW < 70f) shelfFixedW = 0f;
            }
            if (showLayout && (freeW - shelfFixedW) * layoutWeight / (weights - (shelfFixedW > 0f ? shelfWeight : 0f)) < layoutNeedW)
                layoutFixedW = Mathf.Ceil(layoutNeedW);

            int ci = 0;
            if (showSelectCol)
                _serverCols[ci++] = MsrTableColumn.Fixed("##sel", chkW, ImGuiTableColumnFlags.NoSort);
            _serverCols[ci++] = MsrTableColumn.Status(stW);
            string shelfHdr = showPoolTag ? "VDEV · zpool" : "VDEV";
            _serverCols[ci++] = shelfFixedW > 0f
                ? MsrTableColumn.Fixed(shelfHdr, shelfFixedW)
                : MsrTableColumn.Stretch(shelfHdr, shelfWeight);
            if (showLayout)
                _serverCols[ci++] = layoutFixedW > 0f
                    ? MsrTableColumn.Fixed("Layout", layoutFixedW)
                    : MsrTableColumn.Stretch("Layout", layoutWeight);
            _serverCols[ci++] = MsrTableColumn.Stretch("Capacity", capWeight);
            _serverCols[ci++] = MsrTableColumn.Stretch("I/O", ioWeight);
            _serverCols[ci++] = MsrTableColumn.Fixed("SMART", smartW);
            if (showWait) _serverCols[ci++] = MsrTableColumn.Fixed("Wait", waitW);
            _serverCols[ci++] = MsrTableColumn.Actions(actW, "##actions");

            if (!MsrKit.BeginDataTable($"##MsrVeStorageTbl_{grp.GroupName}_{tableIdSuffix}", _serverCols, ci, alignToFrame: true))
                return;

            float effThin = thinRatio > 0.1f ? thinRatio : 1.0f;
            float rowH = Mathf.Ceil(MsrImGuiWidgets.FrameHeight + 8f);
            for (int i = 0; i < members.Count; i++)
            {
                MsrGroupMemberSnapshot m = members[i];
                MsrUnitSnapshot u = m.Unit;
                bool isSel = _selectedStorageRefId == u.ReferenceId;
                bool isBatchChecked = _selectedBatchIds.Contains(u.ReferenceId);

                MsrKit.DataRow((int)(u.ReferenceId & 0x7FFFFFFF), selected: isSel || isBatchChecked, minHeight: rowH);

                // Col 0: Checkbox
                if (showSelectCol)
                {
                    ImGui.TableNextColumn();
                    bool chk = isBatchChecked;
                    if (ImGui.Checkbox("##bchk", ref chk))
                    {
                        if (chk) _selectedBatchIds.Add(u.ReferenceId);
                        else _selectedBatchIds.Remove(u.ReferenceId);
                    }
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint("Select VDEVs to assign hot spares, offline/online, or move between zpools together.", MsrHintTone.Info, "SELECT");
                }

                // Col 1: Status
                (string stTxt, Vector4 stCol, _) = ResolveArrayRowStatus(m.Rack, u);
                MsrKit.CellStatusCol(stTxt, stCol);
                if (ImGui.IsItemHovered())
                    MsrImGuiWidgets.SetHoverHint(ResolveArrayRowStatus(m.Rack, u, withHint: true).hint, MsrHintTone.Info, stTxt);

                // Col 2: VDEV Name + Rack/U/Temp
                ImGui.TableNextColumn();
                if (MsrPaintColors.IsCustomPainted(u.PaintColorIndex))
                {
                    MsrPaintColors.DrawInlinePaintChipOnly(u.PaintColorIndex, "VDEV Paint");
                    ImGui.SameLine(0f, 5f);
                }
                MsrKit.CellAlignText();
                float srvCellW = ImGui.GetContentRegionAvail().x;
                float nameW = ImGui.CalcTextSize(u.DisplayName).x;
                bool hot = m.Rack != null && m.Rack.ChassisTempC >= 45f;
                string uRange = MsrConsoleFormatters.FormatUnitURange(u, "-");
                string poolDisp = showPoolTag ? ShortPoolName(u.ArrayPoolName) : string.Empty;
                string pwrTag = MsrStorageFaultDomain.FormatPowerFeedShort(u.PowerFeedIndex);
                string rackWhere = m.Rack == null || hideRackInLabel
                    ? $"{uRange} · {pwrTag}"
                    : $"{m.Rack.DisplayName} {uRange} · {pwrTag} · {m.Rack.ChassisTempC:F0}°C";
                string srvWhere = showPoolTag ? $"{poolDisp} · {rackWhere}" : rackWhere;
                float whereBudget = srvCellW - nameW - 8f;
                bool whereFits = ImGui.CalcTextSize(srvWhere).x <= whereBudget;
                Vector4 nameCol = isSel ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.TextPrimary;

                if (MsrKit.LinkText(u.DisplayName, nameCol, Mathf.Min(nameW, srvCellW)))
                {
                    if (isSel) _selectedStorageRefId = 0L;
                    else { _selectedStorageRefId = u.ReferenceId; _scrollToDrawerPending = true; }
                }
                if (ImGui.IsItemHovered())
                {
                    string layoutPrefix = showLayout ? string.Empty
                        : $"{MsrStorageArrayMath.FormatRaidGeometryShort(u.ArrayMode, u.ArrayMemberCount > 0 ? u.ArrayMemberCount : u.HealthySsdCount)}{(u.ArraySpareBayIndex >= 0 ? " + spare" : string.Empty)} · ";
                    string poolPart = whereFits || !showPoolTag ? string.Empty : $"{poolDisp} · ";
                    string locPrefix = whereFits || m.Rack == null ? poolPart : $"{poolPart}{m.Rack.DisplayName} {uRange} · {m.Rack.ChassisTempC:F0}°C · ";
                    MsrImGuiWidgets.SetHoverHint(
                        isSel
                            ? $"{locPrefix}{layoutPrefix}Click to close the bays"
                            : $"{locPrefix}{layoutPrefix}Click to see the 8 SSD bays, hot spare and wear",
                        MsrHintTone.Info, "VDEV");
                }
                if (whereFits)
                {
                    ImGui.SameLine(0f, 8f);
                    Vector4 whereCol = u.PowerFeedIndex == 0 ? MsrImGuiStyle.StatusWarn
                                     : (!hideRackInLabel && hot ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextMuted);
                    MsrImGuiWidgets.TextColored(whereCol, srvWhere);
                }
                else if (showPoolTag && whereBudget >= 48f)
                {
                    // Tight: the pool matters more than the rack here, which stays in the hover hint
                    ImGui.SameLine(0f, 8f);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextMuted, poolDisp, whereBudget);
                }
                else if (whereBudget >= 44f)
                {
                    string shortDom = (m.Rack != null && !hideRackInLabel) ? $"{m.Rack.DisplayName} · {pwrTag}" : pwrTag;
                    if (ImGui.CalcTextSize(shortDom).x > whereBudget) shortDom = pwrTag;
                    if (ImGui.CalcTextSize(shortDom).x <= whereBudget)
                    {
                        ImGui.SameLine(0f, 8f);
                        MsrImGuiWidgets.TextColored(u.PowerFeedIndex == 0 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextMuted, shortDom);
                    }
                }

                // Col 3: Layout + spare tag (dead SSDs show up in the SMART column)
                int memCnt = u.ArrayMemberCount > 0 ? u.ArrayMemberCount : u.HealthySsdCount;
                string geomFull = u.SsdCount == 0
                    ? "Empty (0/8)"
                    : MsrStorageArrayMath.FormatRaidGeometryShort(u.ArrayMode, memCnt);
                if (showLayout)
                {
                    ImGui.TableNextColumn();
                    MsrKit.CellAlignText();
                    string geomShort = FormatGeometryCompact(u);

                    string spChip = u.ArraySpareBayIndex >= 0 ? SpareTag : null;
                    float chipsW = MeasureLayoutTags(u);

                    float geomBudget = Mathf.Max(28f, ImGui.GetContentRegionAvail().x - chipsW);
                    string geomShown = (!compact && ImGui.CalcTextSize(geomFull).x <= geomBudget) ? geomFull : geomShort;
                    Vector4 geomCol = u.SsdCount == 0 ? MsrImGuiStyle.TextMuted : MsrImGuiStyle.TextSecondary;
                    MsrImGuiWidgets.TextEllipsis(geomCol, geomShown, geomBudget);
                    if (ImGui.IsItemHovered())
                    {
                        int tol = MsrStorageArrayMath.GetFaultTolerance(u.ArrayMode);
                        MsrImGuiWidgets.SetHoverHint(
                            $"{geomFull} · {u.HealthySsdCount}/{u.SsdCount} SSDs healthy · {(tol > 0 ? $"survives {tol} dead SSD{(tol == 1 ? "" : "s")}" : "no redundancy: one dead SSD loses the data")} · {MsrStorageArrayMath.GetWriteAmplification(u.ArrayMode):F2}x write amplification",
                            tol > 0 ? MsrHintTone.Info : MsrHintTone.Warn, "LAYOUT");
                    }
                    if (spChip != null)
                    {
                        ImGui.SameLine(0f, 6f);
                        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + (MsrImGuiWidgets.FrameHeight - MsrKit.PillHeight) * 0.5f);
                        MsrKit.Tag(spChip, MsrTone.Neutral);
                        if (ImGui.IsItemHovered())
                            MsrImGuiWidgets.SetHoverHint($"Hot spare in bay {u.ArraySpareBayIndex + 1}: takes over when an SSD dies.", MsrHintTone.Info, "SPARE");
                    }
                }

                // Col 4: Dual-Layer Written / Usable visual meter + 80% ZFS CoW tick mark (or cyan INIT formatting meter!)
                bool isFmtInit = u.ArrayRebuildingBayIndex == MsrStorageArrayState.VdevFormatInitIndex;
                float effUsable = u.ArrayUsableTb > 0.01f || u.ArrayHealth == MsrArrayHealth.Offline || isFmtInit ? u.ArrayUsableTb : u.Specs.StorageTb;
                if (isFmtInit)
                {
                    ImGui.TableNextColumn();
                    MsrKit.CellAlignToFrame(MsrKit.CellMeterHeight);
                    if (DrawCellDualKneeMeter(
                        u.ArrayRebuildProgress01,
                        0f,
                        0f,
                        "Formatting", // the percentage is in the Status column
                        MsrImGuiStyle.AccentCyan,
                        overReserved: false))
                        MsrImGuiWidgets.SetHoverHint(
                            $"Formatting as {geomFull} at {u.ArrayRebuildRateGBps:F1} GB/s. Takes data once it reaches 100%.",
                            MsrHintTone.Metric, "ZFS");
                }
                else if (effUsable > 0.01f)
                {
                    float shelfUsedTb = u.ArrayLiveUsedTb; // already includes ArrayReplicaReservedTb
                    bool shelfSnapOnly = u.ArrayReplicaReservedTb > 0.01f && (shelfUsedTb - u.ArrayReplicaReservedTb) < 0.05f;
                    float capFrac = shelfUsedTb / effUsable;
                    float resFrac = u.ArrayAllocatedTb / effUsable;
                    bool overRes = u.ArrayAllocatedTb > effUsable * effThin + 0.1f;
                    Vector4 capFillCol = (u.ArrayIsSanFull || capFrac >= MsrStorageArrayMath.ZfsCowWarnCeilingFrac) ? MsrImGuiStyle.StatusErr
                                       : (u.ArrayIsSanHigh || capFrac >= MsrStorageArrayMath.ZfsCowOptimalCeilingFrac || overRes) ? MsrImGuiStyle.StatusWarn
                                       : shelfSnapOnly ? MsrImGuiStyle.AccentViolet
                                       : MsrImGuiStyle.AccentCyan;

                    ImGui.TableNextColumn();
                    MsrKit.CellAlignToFrame(MsrKit.CellMeterHeight);
                    float capCellW = ImGui.GetContentRegionAvail().x;
                    string capFull = shelfSnapOnly
                        ? $"{u.ArrayReplicaReservedTb:F1} / {effUsable:F0} TB snap"
                        : $"{shelfUsedTb:F1} / {effUsable:F0} TB";
                    string capShort = shelfSnapOnly
                        ? $"{u.ArrayReplicaReservedTb:F1}/{effUsable:F0}T"
                        : $"{shelfUsedTb:F1}/{effUsable:F0}T";
                    string capTxt = (!compact && ImGui.CalcTextSize(capFull).x <= capCellW) ? capFull : capShort;
                    if (DrawCellDualKneeMeter(capFrac, resFrac, MsrStorageArrayMath.ZfsCowOptimalCeilingFrac, capTxt, capFillCol, overRes))
                    {
                        string snapExtra = u.ArrayReplicaReservedTb > 0.01f
                            ? $" · Replica snapshots {MsrHardwareSpecs.FormatStorageTb(u.ArrayReplicaReservedTb)} (1.08x)"
                            : string.Empty;
                        MsrImGuiWidgets.SetHoverHint(
                            $"Written {MsrHardwareSpecs.FormatStorageTb(u.ArrayLiveUsedTb)} of {MsrHardwareSpecs.FormatStorageTb(effUsable)} ({capFrac * 100f:F0}%){snapExtra} · " +
                            $"Reserved {MsrHardwareSpecs.FormatStorageTb(u.ArrayAllocatedTb)} of {MsrHardwareSpecs.FormatStorageTb(effUsable * effThin)} · Tick at 80%: above it, writes slow down",
                            MsrHintTone.Metric, "ZFS");
                    }
                }
                else
                {
                    MsrKit.CellMuted("0 TB");
                }

                // Col 5: VDEV I/O visual meter + 75% zero-lag knee tick mark!
                float effIo = u.ArrayEffectiveIoGbps > 0.01f || u.ArrayHealth == MsrArrayHealth.Offline ? u.ArrayEffectiveIoGbps : u.Specs.StorageThroughputGbps;
                if (effIo > 0.01f)
                {
                    float ioFrac = u.ArrayLiveIoGbps / effIo;
                    Vector4 ioFillCol = ioFrac >= 0.95f ? MsrImGuiStyle.StatusErr
                                      : ioFrac > 0.75f ? MsrImGuiStyle.StatusWarn
                                      : MsrImGuiStyle.AccentCyan;
                    ImGui.TableNextColumn();
                    MsrKit.CellAlignToFrame(MsrKit.CellMeterHeight);
                    float ioCellW = ImGui.GetContentRegionAvail().x;
                    string ioFull = $"{u.ArrayLiveIoGbps:F1} / {effIo:F1} GB/s";
                    string ioShort = $"{u.ArrayLiveIoGbps:F1}/{effIo:F1}G";
                    string ioTxt = (!compact && ioFullW <= ioCellW) ? ioFull : ioShort;
                    float ioWaitMs = u.ArraySanIoDelayMs + u.ArraySanReplicationDelayMs;
                    if (DrawCellDualKneeMeter(ioFrac, 0f, 0.75f, ioTxt, ioFillCol, overReserved: false))
                    {
                        string txgPart = u.ArrayTxgFlushGBps > 0.02f
                            ? $" · TXG Flush {u.ArrayTxgFlushGBps:F1} GB/s"
                            : string.Empty;
                        MsrImGuiWidgets.SetHoverHint(
                            $"Live I/O {u.ArrayLiveIoGbps:F2} of {effIo:F2} GB/s ({ioFrac * 100f:F0}%) (R {u.ArrayLiveReadIoGbps:F2} · W {u.ArrayLiveWriteIoGbps:F2} GB/s){txgPart} · Wait {(ioWaitMs > 0.1f ? $"+{ioWaitMs:F0} ms" : "0 ms")} · Tick at 75%: above it, I/O starts to wait",
                            MsrHintTone.Metric, "ZFS");
                    }
                }
                else
                {
                    MsrKit.CellMuted("0 GB/s");
                }

                // Col 6: Worst SSD SMART %, or how many SSDs are dead
                ImGui.TableNextColumn();
                MsrKit.CellAlignText();
                if (u.SsdCount == 0)
                {
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "—");
                }
                else
                {
                    Vector4 smCol = u.FailedDriveCount > 0 ? MsrImGuiStyle.StatusErr
                                  : u.WorstDriveHealthPct < 15 ? MsrImGuiStyle.StatusWarn
                                  : MsrImGuiStyle.TextSecondary;
                    MsrImGuiWidgets.TextColored(smCol, u.FailedDriveCount > 0 ? $"{u.FailedDriveCount} dead" : $"{u.WorstDriveHealthPct}%");
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint(
                            u.FailedDriveCount > 0
                                ? $"{u.FailedDriveCount} of {u.SsdCount} SSDs failed (0% SMART): pull and replace. Open 'Disks' to inspect bays."
                                : $"Health of the most worn SSD of {u.SsdCount}: {u.WorstDriveHealthPct}%.",
                            u.FailedDriveCount > 0 ? MsrHintTone.Warn : MsrHintTone.Info, "SMART");
                }

                // Col 7: Wait (ms)
                float arrWait = u.ArraySanIoDelayMs + u.ArraySanReplicationDelayMs;
                Vector4 waitCol = arrWait > 15f ? MsrImGuiStyle.StatusErr
                                : arrWait > 2f ? MsrImGuiStyle.StatusWarn
                                : arrWait > 0.1f ? MsrImGuiStyle.TextSecondary
                                : MsrImGuiStyle.TextMuted;
                if (showWait)
                    MsrKit.CellText(arrWait > 0.1f ? $"+{arrWait:F0} ms" : "0 ms", waitCol,
                        arrWait > 0.1f ? "Added to every write. Starts above 80% written, 75% I/O, or saturated HA sync LAN." : "No I/O wait.");

                // Col 8: Actions ('Disks'/'Close', 'Offline'/'Cancel'/'Online', '...')
                MsrRack12U srvAnchor = m.Rack?.RackRef ?? anchorRack;
                bool inMaint = u.IsDraining || u.IsInMaintenance;
                string maintLbl = u.IsDraining ? "Cancel" : (u.IsInMaintenance ? "Online" : "Offline");
                bool hasBackups = u.ArrayReplicaReservedTb > 0.01f;
                bool hasMovableZvols = u.ArrayHealth != MsrArrayHealth.Offline &&
                                       (u.ArrayHostedVolumeCount > 0 ||
                                        u.ArrayAllocatedTb - u.ArrayReplicaReservedTb > 0.01f ||
                                        u.ArrayLiveUsedTb - u.ArrayReplicaReservedTb > 0.01f);
                bool hasLuns = hasBackups || hasMovableZvols || HasVdevHostedData(u);
                bool hasEligibleEvacSibling = false;
                string rowPoolKey = MsrStorageArrayMath.SanitizePoolName(u.ArrayPoolName);
                string rowPoolDisp = MsrStorageArrayMath.FormatPoolDisplayName(rowPoolKey);
                if (hasMovableZvols && !ctx.ViewOnly && !u.IsDraining && !u.ArrayHasMovingVolume)
                {
                    for (int si = 0; si < _storageMembers.Count; si++)
                    {
                        MsrGroupMemberSnapshot sm = _storageMembers[si];
                        MsrUnitSnapshot su = sm.Unit;
                        if (su == null || su.ReferenceId == u.ReferenceId) continue;
                        if (!string.Equals(MsrStorageArrayMath.SanitizePoolName(su.ArrayPoolName), rowPoolKey, StringComparison.OrdinalIgnoreCase)) continue;
                        if (su.IsDraining || su.IsInMaintenance) continue;
                        if (sm.Rack != null && (!sm.Rack.IsOnline || sm.Rack.IsHalted)) continue;
                        if (su.ArrayHealth == MsrArrayHealth.Offline || su.ArrayHealth == MsrArrayHealth.Empty ||
                            su.ArrayRebuildingBayIndex == MsrStorageArrayState.VdevFormatInitIndex) continue;
                        float sUsable = su.ArrayUsableTb > 0.01f ? su.ArrayUsableTb : su.Specs.StorageTb;
                        if (sUsable - su.ArrayLiveUsedTb > 0.1f)
                        {
                            hasEligibleEvacSibling = true;
                            break;
                        }
                    }
                }
                bool canEvacLive = hasEligibleEvacSibling;
                bool locating = MsrLocateBeacon.IsTargetUnit(u.ReferenceId);

                // Hint texts are built after RowActions, only for the action under the mouse
                _rowActions[0] = MsrAction.Ghost("##scfg", isSel ? "Close" : "Disks", MsrTone.Brand, active: isSel);
                _rowActions[1] = MsrAction.Ghost("##smaint", maintLbl, inMaint ? MsrTone.Ok : MsrTone.Warn, disabled: ctx.ViewOnly, active: inMaint);
                _rowActions[2] = MsrAction.Ghost("##sevac", "Evacuate", MsrTone.Info, disabled: !canEvacLive);
                _rowActions[3] = MsrAction.Ghost("##shw", "Hardware tab", MsrTone.Info);
                _rowActions[4] = MsrAction.Ghost("##sloc", locating ? "Stop locating" : "Locate in 3D", MsrTone.Brand, active: locating);
                _rowActions[5] = MsrAction.Danger("##srem", "Remove from cluster", disabled: ctx.ViewOnly || hasLuns, separatorBefore: true);

                ImGui.TableNextColumn();
                Vector2 actCellMin = ImGui.GetCursorScreenPos();
                MsrKit.CellAlignToFrame(MsrKit.PillHeight);
                int act = MsrKit.RowActions(
                    "##sact",
                    _rowActions,
                    6,
                    maxInline: compact ? 0 : 2,
                    foldToMenu: compact,
                    overflowLabel: "...",
                    overflowHint: compact
                        ? "Disks, offline, evacuate, hardware tab, locate, remove."
                        : "Evacuate VDEV, hardware tab, locate, remove.");
                switch (MsrKit.HoveredRowAction)
                {
                    case 0:
                        MsrImGuiWidgets.SetHoverHint(isSel ? "Close VDEV disk drawer." : "Inspect 8 NVMe member disks, hot spare, and SMART wear.", MsrHintTone.Info, "VDEV DISKS");
                        break;
                    case 1:
                        MsrImGuiWidgets.SetHoverHint(
                            u.IsDraining ? "Cancel VDEV evacuation and keep this VDEV online."
                            : u.IsInMaintenance ? "Bring VDEV back online in the zpool (zpool online)."
                            : $"Evacuate ZVOL extents to sibling VDEVs in '{rowPoolDisp}' and offline this VDEV for maintenance (zpool offline). The zpool Capacity bar previews post-drain fill.",
                            MsrHintTone.Info, "ZPOOL OFFLINE");
                        break;
                    case 2:
                        MsrImGuiWidgets.SetHoverHint(
                            canEvacLive
                                ? $"Evacuate all live ZVOL extents onto sibling VDEVs in '{rowPoolDisp}' while keeping this VDEV online."
                                : $"Requires hosted blocks on this VDEV and a healthy sibling VDEV with free space in '{rowPoolDisp}'. Otherwise use 'Migrate ZVOLs...' on the zpool.",
                            MsrHintTone.Info, "EVACUATE VDEV");
                        break;
                    case 3:
                        MsrImGuiWidgets.SetHoverHint("Inspect this 2U VDEV in the Hardware tab.", MsrHintTone.Info, "HARDWARE");
                        break;
                    case 4:
                        MsrImGuiWidgets.SetHoverHint(locating ? "Stop the locate beacon on this VDEV." : "Flash the locate beacon on this 2U VDEV in the world.", MsrHintTone.Info, "LOCATE");
                        break;
                    case 5:
                        MsrImGuiWidgets.SetHoverHint(
                            hasLuns
                                ? "Locked: this VDEV still holds live extents. Evacuate or offline it first."
                                : $"Unassign '{u.DisplayName}' from '{grp.GroupName}' (returns to unassigned hardware).",
                            hasLuns ? MsrHintTone.Warn : MsrHintTone.Info, hasLuns ? "LOCKED" : "UNASSIGN");
                        break;
                }

                // Detect hover over inline 'Offline' ghost button (respecting window hover & clip rect so popups/scroll never false-trigger)
                if (!compact && !inMaint && !ctx.ViewOnly && ImGui.IsWindowHovered())
                {
                    float baysW = MsrKit.MeasureRowAction(isSel ? "Close" : "Disks");
                    float drnW = MsrKit.MeasureRowAction(maintLbl);
                    Vector2 mp = ImGui.GetIO().MousePos;
                    Vector2 winMin = ImGui.GetWindowPos();
                    Vector2 winMax = winMin + ImGui.GetWindowSize();
                    if (mp.x >= winMin.x && mp.x <= winMax.x && mp.y >= winMin.y && mp.y <= winMax.y &&
                        mp.x >= actCellMin.x + baysW + 2f && mp.x <= actCellMin.x + baysW + drnW + 2f &&
                        mp.y >= actCellMin.y && mp.y <= actCellMin.y + rowH)
                    {
                        _currHoveredRowDrainRefId = u.ReferenceId;
                    }
                }

                switch (act)
                {
                    case 0:
                        if (isSel) _selectedStorageRefId = 0L;
                        else { _selectedStorageRefId = u.ReferenceId; _scrollToDrawerPending = true; }
                        break;

                    case 1:
                        if (!ctx.GuardPreviewMutation($"{maintLbl} Maintenance on {u.DisplayName}"))
                        {
                            if (ctx.Motherboard != null && !MsrUiRuntime.IsPreviewMode)
                                ctx.Motherboard.SendSetHostMaintenance(srvAnchor, u.ReferenceId, enter: !inMaint);
                            else
                                MsrHypervisorEngine.SetHostMaintenance(u.ReferenceId, enter: !inMaint, grp.GroupName, out _);
                            feedback.Show(
                                inMaint
                                    ? (u.IsDraining ? $"'{u.DisplayName}' stays in use." : $"'{u.DisplayName}' is back in use.")
                                    : $"Emptying '{u.DisplayName}' for maintenance.",
                                3.8f,
                                inMaint ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.AccentCyan);
                            ctx.RequestRefresh();
                        }
                        break;

                    case 2:
                        if (!ctx.GuardPreviewMutation($"Empty {u.DisplayName}"))
                        {
                            if (ctx.Motherboard != null && !MsrUiRuntime.IsPreviewMode)
                                ctx.Motherboard.SendMoveStorageVolume(u.ReferenceId, -1, 0L, -1);
                            else
                                MsrHypervisorEngine.MoveStorageVolume(u.ReferenceId, -1, 0L, -1, out _);
                            feedback.Show($"Evacuating ZVOL extents from '{u.DisplayName}' onto sibling VDEVs in '{rowPoolDisp}'.", 4.5f, MsrImGuiStyle.AccentCyan);
                            ctx.RequestRefresh();
                        }
                        break;

                    case 3:
                        if (m.Rack != null)
                            ctx.InspectRack(m.Rack.ReferenceId, u.ReferenceId);
                        break;

                    case 4:
                        if (locating)
                            MsrLocateBeacon.Stop();
                        else if (m.Rack != null)
                            MsrLocateBeacon.StartLocateUnit(m.Rack.ReferenceId, u.ReferenceId,
                                $"{u.DisplayName} ({MsrConsoleFormatters.FormatUnitURange(u)} on {m.Rack.DisplayName})");
                        break;

                    case 5:
                        if (!ctx.GuardPreviewMutation($"Unassign {u.DisplayName}"))
                        {
                            ctx.Motherboard?.SendSetUnitGroup(u.TargetThing, string.Empty);
                            if (_selectedStorageRefId == u.ReferenceId) _selectedStorageRefId = 0L;
                            _selectedBatchIds.Remove(u.ReferenceId);
                            ctx.RequestRefresh();
                        }
                        break;
                }

                MsrKit.EndDataRow();
            }

            MsrKit.EndDataTable();
        }

        /// <summary>Returns true while hovered, so the caller only builds the hint text then.</summary>
        private static bool DrawCellDualKneeMeter(
            float liveFrac,
            float resFrac,
            float kneeFrac,
            string text,
            Vector4 fillCol,
            bool overReserved)
        {
            float w = Mathf.Max(24f, ImGui.GetContentRegionAvail().x);
            Vector2 p = ImGui.GetCursorScreenPos();
            float lh = MsrImGuiWidgets.LineHeight;
            ImDrawListPtr dl = ImGui.GetWindowDrawList();

            string shown = MsrImGuiWidgets.TruncateToWidth(text ?? string.Empty, w);
            dl.AddText(p, MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), shown);
            DrawZfsDualKneeTrack(dl, new Vector2(p.x, p.y + lh + 2f), w, 4f, liveFrac, resFrac, kneeFrac, fillCol, overReserved);
            ImGui.Dummy(new Vector2(w, MsrKit.CellMeterHeight));
            return ImGui.IsItemHovered();
        }

        // =====================================================================
        // 8-BAY PHYSICAL NVMe VDEV SHELF DRAWER
        // =====================================================================
        /// <summary>Width of a button drawn without a minimum width (MeasureButtonWidth adds 10 px for fixed-width ones).</summary>
        private static float NaturalButtonWidth(string label)
        {
            return ImGui.CalcTextSize(label).x + ImGui.GetStyle().FramePadding.x * 2f;
        }

        private void DrawVdevShelfDrawer(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            MsrGroupSnapshot grp,
            MsrGroupMemberSnapshot member,
            float thinRatio,
            ref MsrTimedBanner feedback)
        {
            MsrUnitSnapshot u = member.Unit;
            MsrRackSnapshot rk = member.Rack;
            MsrRack12U srvAnchor = rk?.RackRef ?? anchorRack;
            (string stTxt, Vector4 stCol, _) = ResolveArrayRowStatus(rk, u);
            bool rackActive = rk != null && rk.IsOnline && !rk.IsHalted;

            List<MsrGroupMemberSnapshot> navList = _filteredMembers.Count > 0 ? _filteredMembers : _storageMembers;
            int navIdx = -1;
            for (int i = 0; i < navList.Count; i++)
            {
                if (navList[i].Unit.ReferenceId == u.ReferenceId) { navIdx = i; break; }
            }
            if (navIdx < 0)
            {
                navList = _storageMembers;
                for (int i = 0; i < navList.Count; i++)
                {
                    if (navList[i].Unit.ReferenceId == u.ReferenceId) { navIdx = i; break; }
                }
            }

            // Strictly filter evacuation siblings to the SAME ZFS Pool (evacuation never spills across zpools!)
            string drwPoolKey = MsrStorageArrayMath.SanitizePoolName(u.ArrayPoolName);
            string drwPoolDisp = MsrStorageArrayMath.FormatPoolDisplayName(drwPoolKey);
            _healthySiblings.Clear();
            float sumSiblingsFreePhys = 0f;
            for (int i = 0; i < _storageMembers.Count; i++)
            {
                MsrGroupMemberSnapshot cand = _storageMembers[i];
                if (cand.Unit.ReferenceId == u.ReferenceId) continue;
                if (!string.Equals(MsrStorageArrayMath.SanitizePoolName(cand.Unit.ArrayPoolName), drwPoolKey, StringComparison.OrdinalIgnoreCase)) continue;
                if (cand.Rack == null || !cand.Rack.IsOnline || cand.Rack.IsHalted) continue;
                if (cand.Unit.IsDraining || cand.Unit.IsInMaintenance) continue;
                if (cand.Unit.ArrayHealth == MsrArrayHealth.Offline ||
                    cand.Unit.ArrayRebuildingBayIndex == MsrStorageArrayState.VdevFormatInitIndex) continue;
                float candUsable = cand.Unit.ArrayUsableTb > 0.01f ? cand.Unit.ArrayUsableTb : cand.Unit.Specs.StorageTb;
                if (candUsable > 0.05f)
                {
                    _healthySiblings.Add(cand);
                    if (!cand.Unit.ArrayIsSanFull)
                        sumSiblingsFreePhys += Mathf.Max(0f, candUsable * 0.95f - cand.Unit.ArrayLiveUsedTb);
                }
            }

            MsrTimedBanner localFeedback = feedback;
            long nextSelectedId = _selectedStorageRefId;
            bool drwDrainHovered = false;

            MsrImGuiWidgets.FramedCard(
                "VeStorArrayDrawer",
                MsrImGuiStyle.ChildBg,
                MsrImGuiStyle.BorderSubtle,
                stCol,
                3.5f,
                padR =>
                {
                    float drawerRightEdge = ImGui.GetCursorScreenPos().x + ImGui.GetContentRegionAvail().x - padR;
                    float availW = Mathf.Max(160f, ImGui.GetContentRegionAvail().x - padR);
                    int memCnt = u.ArrayMemberCount > 0 ? u.ArrayMemberCount : u.HealthySsdCount;
                    float movableLiveTb = Mathf.Max(0f, u.ArrayLiveUsedTb - u.ArrayReplicaReservedTb);
                    bool hasMovableLuns = movableLiveTb > 0.01f || u.ArrayHostedVolumeCount > 0;
                    bool isBackupOnlyShelf = u.ArrayReplicaReservedTb > 0.01f && !hasMovableLuns;
                    bool hasLuns = hasMovableLuns || u.ArrayAllocatedTb > 0.01f || u.ArrayReplicaReservedTb > 0.01f;
                    bool inMaint = u.IsDraining || u.IsInMaintenance;
                    bool canEvacAll = !ctx.ViewOnly && !u.IsDraining && !u.ArrayHasMovingVolume &&
                                      u.ArrayHealth != MsrArrayHealth.Offline &&
                                      hasMovableLuns && _healthySiblings.Count > 0 && sumSiblingsFreePhys >= movableLiveTb - 0.05f;
                    string maintBtnLbl = u.IsDraining
                        ? (u.ArrayHasPendingPoolMove ? "Cancel move" : "Cancel")
                        : (u.IsInMaintenance ? "Online" : "Offline");
                    string idxTxt = navList.Count > 1 && navIdx >= 0 ? $"{navIdx + 1}/{navList.Count}" : null;

                    float stepW = idxTxt != null
                        ? NaturalButtonWidth("<") + NaturalButtonWidth(">") + ImGui.CalcTextSize(idxTxt).x + 18f
                        : 0f;
                    float evacW = !ctx.ViewOnly ? NaturalButtonWidth("Evacuate") + 6f : 0f;
                    float maintW = !ctx.ViewOnly ? NaturalButtonWidth(maintBtnLbl) + 6f : 0f;
                    float closeW = NaturalButtonWidth("Close");
                    float totalRightW = stepW + evacW + maintW + closeW + padR;

                    // Status and name first; where it sits and how it is laid out only when the row has room
                    bool oneRow = availW > totalRightW + 240f;
                    MsrKit.EntityTitle(u.DisplayName, stTxt, stCol, oneRow ? totalRightW : padR);
                    float metaBudgetW = drawerRightEdge - ImGui.GetItemRectMax().x - 12f - (oneRow ? totalRightW - padR + 12f : 0f);
                    if (metaBudgetW > 110f)
                    {
                        string layoutTxt = MsrStorageArrayMath.FormatRaidGeometryShort(u.ArrayMode, memCnt);
                        string meta = rk != null
                            ? $"{layoutTxt} · {rk.DisplayName} {MsrConsoleFormatters.FormatUnitURange(u, "-")}"
                            : layoutTxt;
                        if (ImGui.CalcTextSize(meta).x > metaBudgetW) meta = layoutTxt;
                        ImGui.SameLine(0f, 12f);
                        MsrKit.CellAlignText();
                        MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextMuted, meta, metaBudgetW);
                    }
                    if (oneRow)
                    {
                        ImGui.SameLine();
                        MsrImGuiWidgets.AlignRight(totalRightW, 8f);
                    }

                    if (navList.Count > 1 && navIdx >= 0)
                    {
                        if (MsrImGuiWidgets.Button("<##DrwPrevSrv", MsrImGuiStyle.ToneDark))
                            nextSelectedId = navList[(navIdx - 1 + navList.Count) % navList.Count].Unit.ReferenceId;
                        if (idxTxt != null)
                        {
                            ImGui.SameLine(0f, 5f);
                            MsrKit.CellAlignText();
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, idxTxt);
                        }
                        ImGui.SameLine(0f, 5f);
                        if (MsrImGuiWidgets.Button(">##DrwNextSrv", MsrImGuiStyle.ToneDark))
                            nextSelectedId = navList[(navIdx + 1) % navList.Count].Unit.ReferenceId;
                        ImGui.SameLine(0f, 8f);
                    }

                    if (!ctx.ViewOnly && !canEvacAll) ImGui.BeginDisabled(true);
                    if (!ctx.ViewOnly && ctx.ControlButton("Evacuate##DrwEvacAll", MsrImGuiStyle.ToneDark) && canEvacAll)
                    {
                        if (!ctx.GuardPreviewMutation("Evacuate VDEV"))
                        {
                            if (ctx.Motherboard != null && !MsrUiRuntime.IsPreviewMode)
                                ctx.Motherboard.SendMoveStorageVolume(u.ReferenceId, -1, 0L, -1);
                            else
                                MsrHypervisorEngine.MoveStorageVolume(u.ReferenceId, -1, 0L, -1, out _);
                            localFeedback.Show($"Evacuating ZVOL extents from '{u.DisplayName}' onto sibling VDEVs in '{drwPoolDisp}'.", 4.5f, MsrImGuiStyle.AccentCyan);
                            ctx.RequestRefresh();
                        }
                    }
                    if (!ctx.ViewOnly && !canEvacAll)
                    {
                        ImGui.EndDisabled();
                        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled) && hasLuns)
                        {
                            string evacHint = isBackupOnlyShelf
                                ? "This VDEV holds replicated ZFS snapshots. Disable or redirect incoming ZFS Recv streams first."
                                : u.ArrayHealth == MsrArrayHealth.Offline
                                    ? "VDEV is faulted — replace failed SSDs first."
                                    : _healthySiblings.Count == 0
                                        ? $"Requires another online VDEV in '{drwPoolDisp}'. Otherwise use 'Migrate ZVOLs...' on the zpool."
                                        : $"Sibling VDEVs in '{drwPoolDisp}' have {sumSiblingsFreePhys:F1} TB free, but {movableLiveTb:F1} TB is needed.";
                            MsrImGuiWidgets.SetHoverHint(evacHint, MsrHintTone.Warn, "EVACUATE VDEV");
                        }
                    }

                    if (!ctx.ViewOnly)
                    {
                        ImGui.SameLine(0f, 6f);
                        if (ctx.ControlButton($"{maintBtnLbl}##DrwMaintBtn", MsrImGuiStyle.ToneDark))
                        {
                            if (!ctx.GuardPreviewMutation($"{maintBtnLbl} on {u.DisplayName}"))
                            {
                                if (ctx.Motherboard != null && !MsrUiRuntime.IsPreviewMode)
                                    ctx.Motherboard.SendSetHostMaintenance(srvAnchor, u.ReferenceId, enter: !inMaint);
                                else
                                    MsrHypervisorEngine.SetHostMaintenance(u.ReferenceId, enter: !inMaint, grp.GroupName, out _);
                                localFeedback.Show(
                                    inMaint
                                        ? $"VDEV '{u.DisplayName}' is back online."
                                        : $"Draining VDEV '{u.DisplayName}' for offline maintenance.",
                                    4.0f,
                                    inMaint ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.AccentCyan);
                                ctx.RequestRefresh();
                            }
                        }
                        if (!inMaint && ImGui.IsItemHovered())
                            drwDrainHovered = true;
                        ImGui.SameLine(0f, 6f);
                    }

                    if (MsrImGuiWidgets.Button("Close##DrwClose", MsrImGuiStyle.ToneDark))
                        nextSelectedId = 0L;

                    if (u.IsDraining)
                    {
                        ImGui.Spacing();
                        string drnBarTxt = u.ArrayHasPendingPoolMove
                            ? $"Evacuating {u.MaintenanceDrainProgress01 * 100f:F0}%, then attaches to '{MsrStorageArrayMath.FormatPoolDisplayName(u.ArrayPendingPoolMoveTarget)}'"
                            : $"Draining {u.MaintenanceDrainProgress01 * 100f:F0}%, then offline (maint)";
                        MsrImGuiWidgets.UsageBar(u.MaintenanceDrainProgress01, drnBarTxt, MsrImGuiStyle.AccentCyan, rightInset: padR);
                    }
                    else if (u.IsInMaintenance)
                    {
                        ImGui.Spacing();
                        bool quiesced = u.ArrayHostedVolumeCount > 0 || u.ArrayLiveUsedTb > 0.05f;
                        MsrKit.Callout(
                            "##DrwMaintCallout",
                            quiesced ? MsrTone.Info : MsrTone.Warn,
                            quiesced ? "VDEV offline (maint): hosted ZVOLs are quiesced" : "VDEV offline (maint): empty & safe for hardware work",
                            quiesced
                                ? "No SLA crash penalty while quiesced. Click 'Evacuate' to offload blocks to siblings, or swap SSDs and click 'Online'."
                                : "0 live blocks on this VDEV. Safe to swap NVMe SSDs or dismantle the 2U chassis.",
                            rightInset: padR);
                    }

                    if (u.ArrayHealth == MsrArrayHealth.Offline)
                    {
                        ImGui.Spacing();
                        bool canReinit = !ctx.ViewOnly && u.FailedDriveCount == 0 && u.HealthySsdCount > 0;
                        string faultMsg = u.FailedDriveCount > 0
                            ? $"Replace the {u.FailedDriveCount} failed SSD(s). The VDEV will auto-reinitialize; then resync affected ZVOLs from WAN."
                            : u.HealthySsdCount == 0
                                ? "Seat healthy NVMe SSDs. The VDEV will auto-reinitialize; then resync affected ZVOLs from WAN."
                                : $"Seat the missing SSDs, or initialize the {u.HealthySsdCount} healthy disk(s) now with 'Reinitialize'. Then resync affected ZVOLs from WAN.";
                        MsrKit.Callout(
                            "##DrwFaultCallout",
                            MsrTone.Danger,
                            "VDEV FAULTED: parity tolerance exceeded",
                            faultMsg,
                            rightInset: padR);
                        if (canReinit)
                        {
                            ImGui.Spacing();
                            if (ctx.ControlButton($"Reinitialize ({u.HealthySsdCount} SSDs)##DrwReinitVdev", MsrImGuiStyle.ToneOrange))
                            {
                                _batchRefIdScratch.Clear();
                                _batchRefIdScratch.Add(u.ReferenceId);
                                string reinitPool = MsrStorageArrayMath.SanitizePoolName(u.ArrayPoolName);
                                MsrRaidMode reinitTopo = MsrHypervisorEngine.GetStoragePoolVdevMode(snap.ScopeId, grp.GroupName, reinitPool);
                                DispatchStoragePoolOp(
                                    ctx, snap, srvAnchor, grp.GroupName,
                                    MsrStoragePoolOp.ReinitializeVdev,
                                    reinitPool,
                                    reinitTopo,
                                    _batchRefIdScratch,
                                    0,
                                    $"Formatting '{u.DisplayName}' with {u.HealthySsdCount} healthy SSD(s).",
                                    MsrImGuiStyle.StatusOk,
                                    ref localFeedback);
                            }
                        }
                    }

                    if (u.ArrayRebuildingBayIndex >= 0 || u.ArrayHealth == MsrArrayHealth.Rebuilding)
                    {
                        ImGui.Spacing();
                        bool isVdevFmt = u.ArrayRebuildingBayIndex == MsrStorageArrayState.VdevFormatInitIndex;
                        string rebTarget = isVdevFmt
                            ? $"Formatting as {MsrStorageArrayMath.FormatRaidGeometryShort(u.ArrayMode, memCnt)}"
                            : u.ArrayRebuildingBayIndex == MsrStorageArrayState.ParityInitRebuildIndex
                                ? "Building redundancy"
                                : $"Resilvering onto bay {u.ArrayRebuildingBayIndex + 1}";
                        string proTag = !isVdevFmt && u.ArrayIsProactiveRebuild ? " · 1.5x speed, old SSD still alive" : string.Empty;
                        string rateTag = u.ArrayRebuildRateGBps > 0.01f ? $" · {u.ArrayRebuildRateGBps:F2} GB/s" : string.Empty;
                        MsrImGuiWidgets.UsageBar(
                            u.ArrayRebuildProgress01,
                            $"{rebTarget}: {u.ArrayRebuildProgress01 * 100f:F0}%{rateTag}{proTag}",
                            MsrImGuiStyle.AccentCyan,
                            rightInset: padR);
                    }
                    else if (u.ArraySpareDelaySec > 0.1f)
                    {
                        ImGui.Spacing();
                        MsrImGuiWidgets.Badge($"Hot spare takes over in {u.ArraySpareDelaySec:F1}s", MsrImGuiStyle.StatusWarn);
                    }

                    ImGui.Spacing();

                    // Settings row: hot spare, zpool, and how many SSDs are fine
                    string curPoolKey = MsrStorageArrayMath.SanitizePoolName(u.ArrayPoolName);
                    string curPoolDisp = MsrStorageArrayMath.FormatPoolDisplayName(curPoolKey);
                    MsrRaidMode poolTargetTopo = MsrHypervisorEngine.GetStoragePoolVdevMode(snap.ScopeId, grp.GroupName, curPoolKey);
                    bool underWidth = u.ArrayMode != poolTargetTopo && u.HealthySsdCount < MsrStorageArrayMath.GetMinLogicalMembers(poolTargetTopo);

                    // Hot Spare selector
                    bool showSpare = u.ArrayMode != MsrRaidMode.Jbod;
                    ImGui.PushStyleColor(ImGuiCol.Button, MsrImGuiStyle.CardHoverBg); // quiet combo arrows
                    ImGui.PushStyleColor(ImGuiCol.ButtonHovered, MsrImGuiStyle.Border);
                    if (showSpare)
                    {
                        MsrStorageArrayState liveArr = MsrHypervisorEngine.GetStorageArrayState(u.ReferenceId);
                        MsrKit.CellAlignText();
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "Hot spare");
                        ImGui.SameLine(0f, 8f);
                        string spareLbl = u.ArraySpareBayIndex >= 0 ? $"Bay {u.ArraySpareBayIndex + 1}" : "None";
                        ImGui.SetNextItemWidth(122f);
                        if (!ctx.ViewOnly && ImGui.BeginCombo("##DrwSpareCombo", spareLbl))
                        {
                            if (ImGui.Selectable("None##sp_clr", u.ArraySpareBayIndex < 0))
                            {
                                if (!ctx.GuardPreviewMutation("Clear Hot Spare") && u.UnitRef is MsrStorageServer srvClr)
                                {
                                    if (ctx.Motherboard != null && !MsrUiRuntime.IsPreviewMode)
                                        ctx.Motherboard.SendSetStorageHotSpare(srvClr, -1);
                                    else
                                        MsrHypervisorEngine.SetStorageHotSpare(srvClr, -1, out _);
                                    localFeedback.Show($"Cleared Hot Spare on '{u.DisplayName}'.", 3.5f, MsrImGuiStyle.AccentCyan);
                                    ctx.RequestRefresh();
                                }
                            }
                            CountHealthyBaysFromSnapshot(u);
                            for (int b = 0; b < u.Slots.Count && b < 8; b++)
                            {
                                MsrSlotSnapshot ss = u.Slots[b];
                                if (ss == null || !ss.IsOccupied || ss.SmartHealthPct == 0) continue;
                                if (ss.BayRole == MsrBayRole.EvictedFailed || ss.BayRole == MsrBayRole.Failed) continue;

                                bool isCurSpare = u.ArraySpareBayIndex == b;
                                bool canSpare = isCurSpare;
                                bool shrinksMembers = false;
                                float spProjTb = u.ArrayUsableTb;
                                string spReason = string.Empty;
                                MsrStorageUnitArrayMirror spMir = default;
                                if (!isCurSpare && liveArr != null)
                                {
                                    canSpare = MsrStorageTopologyMath.TryPreviewAssignHotSpare(
                                        liveArr, b, thinRatio,
                                        _bayTierScratch, _bayOccScratch, _bayHealthyScratch,
                                        out spMir, out spProjTb, out shrinksMembers, out spReason);
                                }
                                else if (!isCurSpare)
                                {
                                    canSpare = ss.BayRole == MsrBayRole.Unassigned;
                                }

                                string itemLbl = isCurSpare
                                    ? $"Bay {b + 1} (T{ss.InstalledTier}, current)##sp_{b}"
                                    : shrinksMembers
                                        ? $"Bay {b + 1} (T{ss.InstalledTier}, VDEV shrinks to {spProjTb:F0} TB)##sp_{b}"
                                        : $"Bay {b + 1} (T{ss.InstalledTier}, {MsrServerBaySchematics.BayRoleName(ss.BayRole).ToLowerInvariant()})##sp_{b}";

                                if (!canSpare) ImGui.BeginDisabled(true);
                                if (ImGui.Selectable(itemLbl, isCurSpare) && canSpare && !isCurSpare)
                                {
                                    if (!ctx.GuardPreviewMutation($"Assign Spare Bay {b + 1}") && u.UnitRef is MsrStorageServer srvSet)
                                    {
                                        if (ctx.Motherboard != null && !MsrUiRuntime.IsPreviewMode)
                                            ctx.Motherboard.SendSetStorageHotSpare(srvSet, b);
                                        else
                                            MsrHypervisorEngine.SetStorageHotSpare(srvSet, b, out _);
                                        localFeedback.Show(
                                            shrinksMembers
                                                ? $"Released Bay {b + 1} as Hot Spare on '{u.DisplayName}' ({MsrStorageArrayMath.FormatRaidGeometryShort(u.ArrayMode, spMir.MemberCount)} · {spProjTb:F0} TB usable)."
                                                : $"Assigned Bay {b + 1} as standby Hot Spare on '{u.DisplayName}'.",
                                            4.0f, MsrImGuiStyle.AccentCyan);
                                        ctx.RequestRefresh();
                                    }
                                }
                                if (!canSpare)
                                {
                                    ImGui.EndDisabled();
                                    if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled) && !string.IsNullOrEmpty(spReason))
                                        MsrImGuiWidgets.SetHoverHint(spReason, MsrHintTone.Warn, "SPARE");
                                }
                            }
                            ImGui.EndCombo();
                        }
                        else if (ctx.ViewOnly)
                        {
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, spareLbl);
                        }
                    }

                    // Per-VDEV zpool membership selector (instant when empty; Drain & Move when siblings in current pool can absorb blocks!)
                    bool vdevHasData = HasVdevHostedData(u);
                    bool vdevHasBackups = u.ArrayReplicaReservedTb > 0.01f;
                    bool canDrainAndMoveHere = !vdevHasData || u.IsDraining ||
                                               (!vdevHasBackups && u.ArrayHealth != MsrArrayHealth.Offline &&
                                                _healthySiblings.Count > 0 && (u.ArrayLiveUsedTb <= 0.05f || sumSiblingsFreePhys >= u.ArrayLiveUsedTb - 0.05f));
                    string comboPreview = u.IsDraining && u.ArrayHasPendingPoolMove
                        ? $"-> {MsrStorageArrayMath.FormatPoolDisplayName(u.ArrayPendingPoolMoveTarget)}"
                        : curPoolDisp;
                    float drwPoolComboW = Mathf.Ceil(Mathf.Max(
                        ImGui.CalcTextSize(MsrStorageArrayMath.DefaultPoolLabel).x,
                        ImGui.CalcTextSize(comboPreview).x) + MsrImGuiWidgets.FrameHeight + 22f);
                    float poolSelW = ImGui.CalcTextSize("zpool").x + 8f + drwPoolComboW;
                    if (showSpare && drawerRightEdge - (ImGui.GetItemRectMax().x + 20f) >= poolSelW)
                        ImGui.SameLine(0f, 20f);

                    MsrKit.CellAlignText();
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "zpool");
                    ImGui.SameLine(0f, 8f);
                    if (!ctx.ViewOnly)
                    {
                        if (!canDrainAndMoveHere) ImGui.BeginDisabled(true);
                        ImGui.SetNextItemWidth(drwPoolComboW);
                        if (ImGui.BeginCombo("##DrwPoolCombo", comboPreview))
                        {
                            bool isDef = string.IsNullOrEmpty(curPoolKey);
                            string defLbl = isDef
                                ? $"{MsrStorageArrayMath.DefaultPoolLabel} (current)##drwp_def"
                                : (vdevHasData
                                    ? $"Evacuate, then attach to {MsrStorageArrayMath.DefaultPoolLabel}##drwp_def"
                                    : $"{MsrStorageArrayMath.DefaultPoolLabel}##drwp_def");
                            if (ImGui.Selectable(defLbl, isDef) && !isDef)
                            {
                                _batchRefIdScratch.Clear();
                                _batchRefIdScratch.Add(u.ReferenceId);
                                MsrRaidMode defTopo = MsrHypervisorEngine.GetStoragePoolVdevMode(snap.ScopeId, grp.GroupName, string.Empty);
                                DispatchStoragePoolOp(
                                    ctx, snap, srvAnchor, grp.GroupName,
                                    vdevHasData ? MsrStoragePoolOp.DrainAndMoveServersToPool : MsrStoragePoolOp.AssignServersToPool,
                                    string.Empty,
                                    defTopo,
                                    _batchRefIdScratch,
                                    0,
                                    vdevHasData
                                        ? $"Evacuating '{u.DisplayName}', then attaching to {MsrStorageArrayMath.DefaultPoolLabel}."
                                        : $"Attached empty VDEV '{u.DisplayName}' -> {MsrStorageArrayMath.DefaultPoolLabel}.",
                                    MsrImGuiStyle.AccentCyan,
                                    ref localFeedback);
                            }
                            for (int pi = 0; pi < _knownCustomPools.Count; pi++)
                            {
                                string cPool = _knownCustomPools[pi];
                                bool isThis = string.Equals(curPoolKey, cPool, StringComparison.OrdinalIgnoreCase);
                                string cLbl = isThis
                                    ? $"{cPool} (current)##drwp_{pi}"
                                    : (vdevHasData ? $"Evacuate, then attach to {cPool}##drwp_{pi}" : $"{cPool}##drwp_{pi}");
                                if (ImGui.Selectable(cLbl, isThis) && !isThis)
                                {
                                    _batchRefIdScratch.Clear();
                                    _batchRefIdScratch.Add(u.ReferenceId);
                                    MsrRaidMode pTopo = MsrHypervisorEngine.GetStoragePoolVdevMode(snap.ScopeId, grp.GroupName, cPool);
                                    DispatchStoragePoolOp(
                                        ctx, snap, srvAnchor, grp.GroupName,
                                        vdevHasData ? MsrStoragePoolOp.DrainAndMoveServersToPool : MsrStoragePoolOp.AssignServersToPool,
                                        cPool,
                                        pTopo,
                                        _batchRefIdScratch,
                                        0,
                                        vdevHasData
                                            ? $"Evacuating '{u.DisplayName}', then attaching to '{cPool}'."
                                            : $"Attached empty VDEV '{u.DisplayName}' -> zpool '{cPool}'.",
                                        MsrImGuiStyle.AccentCyan,
                                        ref localFeedback);
                                }
                            }
                            ImGui.Separator();
                            string newOptLbl = vdevHasData
                                ? "+ New zpool (evacuates VDEV first)...##drwp_new"
                                : "+ New zpool...##drwp_new";
                            if (ImGui.Selectable(newOptLbl, false))
                            {
                                _batchRefIdScratch.Clear();
                                _batchRefIdScratch.Add(u.ReferenceId);
                                OpenCreateZpoolModal(ctx, snap, grp, _batchRefIdScratch);
                            }
                            ImGui.EndCombo();
                        }
                        if (!canDrainAndMoveHere)
                        {
                            ImGui.EndDisabled();
                            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                            {
                                string lockTip = _healthySiblings.Count == 0
                                    ? $"Locked: this VDEV holds live data and '{curPoolDisp}' has no sibling VDEV to absorb it. Use 'Migrate ZVOLs...' on the zpool instead."
                                    : $"Locked: sibling VDEVs in '{curPoolDisp}' have {sumSiblingsFreePhys:F1} TB free, but {u.ArrayLiveUsedTb:F1} TB is needed.";
                                MsrImGuiWidgets.SetHoverHint(lockTip, MsrHintTone.Warn, "ZPOOL LOCKED");
                            }
                        }
                        else if (vdevHasData && ImGui.IsItemHovered())
                        {
                            MsrImGuiWidgets.SetHoverHint(
                                $"Evacuates {u.ArrayLiveUsedTb:F1} TB onto sibling VDEVs in '{curPoolDisp}' first, then attaches this VDEV to the selected zpool.",
                                MsrHintTone.Info, "ZPOOL");
                        }
                    }
                    else
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, curPoolDisp);
                    }
                    ImGui.PopStyleColor(2);

                    string bayNote = underWidth
                        ? $"{MsrStorageArrayMath.FormatRaidModeShort(poolTargetTopo)} needs {MsrStorageArrayMath.GetMinLogicalMembers(poolTargetTopo)}+ SSDs, {u.HealthySsdCount} healthy"
                        : u.SsdCount == 0 ? "No SSDs installed"
                        : $"{u.HealthySsdCount}/{u.SsdCount} SSDs healthy";
                    if (drawerRightEdge - ImGui.GetItemRectMax().x - 20f >= ImGui.CalcTextSize(bayNote).x)
                        ImGui.SameLine(0f, 20f);
                    MsrKit.CellAlignText();
                    MsrImGuiWidgets.TextColored(underWidth ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextMuted, bayNote);

                    ImGui.Spacing();

                    // The 8 bays
                    float uLoad = MsrHypervisorEngine.GetUnitLoad(u.ReferenceId);
                    MsrServerBaySchematics.DrawStorageDriveBays(u, rackActive, uLoad, rightInset: padR, showHeader: false);
                });

            if (drwDrainHovered)
                _currHoveredRowDrainRefId = u.ReferenceId;
            _selectedStorageRefId = nextSelectedId;
            feedback = localFeedback;
        }

        // =====================================================================
        // DISPATCHERS & ZERO-GC BUCKET BUILDERS
        // =====================================================================
        private void DispatchStoragePoolOp(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            string groupName,
            MsrStoragePoolOp op,
            string poolName,
            MsrRaidMode vdevMode,
            List<long> targetRefIds,
            int contractId,
            string fallbackMsg,
            Vector4 bannerColor,
            ref MsrTimedBanner feedback,
            string destPoolName = null)
        {
            if (ctx.GuardPreviewMutation($"ZFS Pool {op} ({MsrStorageArrayMath.FormatPoolDisplayName(poolName)})"))
                return;

            if (ctx.Motherboard != null && !MsrUiRuntime.IsPreviewMode)
            {
                ctx.Motherboard.SendStoragePoolAction(
                    anchorRack, op, groupName, poolName, MsrPlacementPolicy.Balanced, targetRefIds, contractId, vdevMode, destPoolName);
                feedback.Show(fallbackMsg, 4.2f, bannerColor);
            }
            else
            {
                _batchSrvScratch.Clear();
                if (targetRefIds != null)
                {
                    for (int i = 0; i < targetRefIds.Count; i++)
                    {
                        MsrGroupMemberSnapshot m = FindStorageMemberByRefId(targetRefIds[i]);
                        if (m?.Unit?.UnitRef is MsrStorageServer srv)
                            _batchSrvScratch.Add(srv);
                    }
                }
                if (MsrHypervisorEngine.ExecuteStoragePoolAction(
                        snap != null ? snap.ScopeId : 0L,
                        groupName,
                        op,
                        poolName,
                        MsrPlacementPolicy.Balanced,
                        _batchSrvScratch,
                        contractId,
                        out string fb,
                        vdevMode,
                        destPoolName))
                {
                    feedback.Show(!string.IsNullOrEmpty(fb) ? fb : fallbackMsg, 4.2f, bannerColor);
                }
                else
                {
                    feedback.Show(!string.IsNullOrEmpty(fb) ? fb : fallbackMsg, 4.2f, string.IsNullOrEmpty(fb) ? bannerColor : MsrImGuiStyle.StatusWarn);
                }
            }
            ctx.RequestRefresh();
        }

        private void DispatchBatchStorageOp(
            MsrConsoleContext ctx,
            MsrRack12U anchorRack,
            MsrBatchStorageOp op,
            int modeOrArg,
            List<long> targetRefIds,
            string fallbackMsg,
            Vector4 bannerColor,
            ref MsrTimedBanner feedback)
        {
            if (targetRefIds == null || targetRefIds.Count == 0) return;
            if (ctx.GuardPreviewMutation($"Batch VDEV {op} ({targetRefIds.Count})"))
                return;

            if (ctx.Motherboard != null && !MsrUiRuntime.IsPreviewMode)
            {
                ctx.Motherboard.SendBatchStorageAction(anchorRack, op, modeOrArg, targetRefIds);
                feedback.Show(fallbackMsg, 4.2f, bannerColor);
            }
            else
            {
                _batchSrvScratch.Clear();
                for (int i = 0; i < targetRefIds.Count; i++)
                {
                    MsrGroupMemberSnapshot m = FindStorageMemberByRefId(targetRefIds[i]);
                    if (m?.Unit?.UnitRef is MsrStorageServer srv)
                        _batchSrvScratch.Add(srv);
                }
                if (MsrHypervisorEngine.ExecuteBatchStorageAction(op, modeOrArg, _batchSrvScratch, out _, out _, out string fb))
                    feedback.Show(fb, 4.2f, bannerColor);
                else
                    feedback.Show(fallbackMsg, 4.2f, bannerColor);
            }
            ctx.RequestRefresh();
        }

        private void RebuildKnownCustomPools(MsrNetworkSnapshot snap, MsrGroupSnapshot grp)
        {
            _knownCustomPools.Clear();
            MsrVeClusterConfig cfg = MsrHypervisorContext.FindClusterConfig(snap.ScopeId, grp.GroupName);
            if (cfg != null)
            {
                for (int i = 0; i < cfg.StoragePools.Count; i++)
                {
                    string clean = MsrStorageArrayMath.SanitizePoolName(cfg.StoragePools[i].PoolName);
                    if (!string.IsNullOrEmpty(clean) && !ContainsPoolIgnoreCase(_knownCustomPools, clean))
                        _knownCustomPools.Add(clean);
                }
            }

            bool hasAnyDefaultMember = false;
            for (int i = 0; i < _storageMembers.Count; i++)
            {
                string clean = MsrStorageArrayMath.SanitizePoolName(_storageMembers[i].Unit.ArrayPoolName);
                if (string.IsNullOrEmpty(clean))
                    hasAnyDefaultMember = true;
                else if (!ContainsPoolIgnoreCase(_knownCustomPools, clean))
                    _knownCustomPools.Add(clean);
            }

            _knownCustomPools.Sort((a, b) => MsrSiteNetworkConfig.CompareNaturalNames(a, b));
            _totalDefinedPoolCount = _knownCustomPools.Count + (hasAnyDefaultMember || _knownCustomPools.Count == 0 ? 1 : 0);
        }

        private static bool ContainsPoolIgnoreCase(List<string> list, string name)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], name, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private void BuildPoolBuckets(MsrNetworkSnapshot snap, MsrGroupSnapshot grp)
        {
            for (int i = 0; i < _poolBuckets.Count; i++)
            {
                _poolBuckets[i].Members.Clear();
                _poolBuckets[i].AllPoolMembers.Clear();
                _poolBuckets[i].Zvols.Clear();
                _poolBuckets[i].IncomingReplicaSources.Clear();
                _poolBucketPool.Add(_poolBuckets[i]);
            }
            _poolBuckets.Clear();
            _poolBucketLookup.Clear();

            int unfilteredDefaultCount = 0;
            for (int i = 0; i < _storageMembers.Count; i++)
            {
                if (MsrStorageArrayMath.IsDefaultPoolName(_storageMembers[i].Unit.ArrayPoolName))
                    unfilteredDefaultCount++;
            }

            MsrHypervisorEngine.GetStoragePoolReplicationConfig(
                snap.ScopeId, grp.GroupName, string.Empty, out string defReplTarget, out _, out _);
            bool defaultHasReplication = !string.IsNullOrEmpty(defReplTarget);

            if (unfilteredDefaultCount > 0 || _knownCustomPools.Count == 0 || defaultHasReplication)
            {
                PoolBucket defB = RentPoolBucket(
                    string.Empty,
                    MsrStorageArrayMath.DefaultPoolLabel,
                    isDefault: true,
                    MsrHypervisorEngine.GetStoragePoolVdevMode(snap.ScopeId, grp.GroupName, string.Empty));
                _poolBuckets.Add(defB);
                _poolBucketLookup[string.Empty] = defB;
            }

            for (int i = 0; i < _knownCustomPools.Count; i++)
            {
                string cPool = _knownCustomPools[i];
                PoolBucket cb = RentPoolBucket(
                    cPool,
                    cPool,
                    isDefault: false,
                    MsrHypervisorEngine.GetStoragePoolVdevMode(snap.ScopeId, grp.GroupName, cPool));
                _poolBuckets.Add(cb);
                _poolBucketLookup[cPool] = cb;
            }

            // Populate unfiltered pool stats (used for Pool Header Gauges, Chiclets, & Hover Drain Projection)
            for (int i = 0; i < _storageMembers.Count; i++)
            {
                MsrGroupMemberSnapshot mem = _storageMembers[i];
                MsrUnitSnapshot u = mem.Unit;
                string pKey = MsrStorageArrayMath.SanitizePoolName(u.ArrayPoolName);
                if (!_poolBucketLookup.TryGetValue(pKey, out PoolBucket b))
                {
                    bool isDef = string.IsNullOrEmpty(pKey);
                    b = RentPoolBucket(
                        pKey,
                        MsrStorageArrayMath.FormatPoolDisplayName(pKey),
                        isDef,
                        MsrHypervisorEngine.GetStoragePoolVdevMode(snap.ScopeId, grp.GroupName, pKey));
                    _poolBuckets.Add(b);
                    _poolBucketLookup[pKey] = b;
                }

                b.AllPoolMembers.Add(mem);
                b.TotalMemberCount++;
                b.TotalSsdCount += u.SsdCount;
                bool rackOnline = mem.Rack == null || (mem.Rack.IsOnline && !mem.Rack.IsHalted);
                bool inMaint = u.IsDraining || u.IsInMaintenance;
                if (inMaint) b.MaintCount++;

                bool isFormattingVdev = u.ArrayRebuildingBayIndex == MsrStorageArrayState.VdevFormatInitIndex;
                float effUsable = u.ArrayUsableTb > 0.01f || u.ArrayHealth == MsrArrayHealth.Offline || isFormattingVdev ? u.ArrayUsableTb : u.Specs.StorageTb;
                float effIo = u.ArrayEffectiveIoGbps > 0.01f || u.ArrayHealth == MsrArrayHealth.Offline || isFormattingVdev ? u.ArrayEffectiveIoGbps : u.Specs.StorageThroughputGbps;

                if (rackOnline && u.ArrayHealth != MsrArrayHealth.Offline && !inMaint)
                {
                    b.UsableTb += effUsable;
                    b.EffectiveIoGbps += effIo;
                    b.OnlineActiveCount++;
                    b.ActiveOnlyUsableTb += effUsable;
                    if (u.ArrayHealth != MsrArrayHealth.Empty && !isFormattingVdev && effUsable > 0.01f)
                        b.OnlineActivePopulatedCount++;
                }
                b.LiveTb += u.ArrayLiveUsedTb;
                b.ReservedTb += u.ArrayAllocatedTb;
                b.LiveIoGbps += u.ArrayLiveIoGbps;
                b.LiveReadIoGbps += u.ArrayLiveReadIoGbps;
                b.LiveWriteIoGbps += u.ArrayLiveWriteIoGbps;
                b.ActiveTxgFlushGBps += u.ArrayTxgFlushGBps;
                float shelfDelay = u.ArraySanIoDelayMs + u.ArraySanReplicationDelayMs;
                if (shelfDelay > b.WorstDelayMs)
                    b.WorstDelayMs = shelfDelay;
                b.ReplicaReservedTb += u.ArrayReplicaReservedTb;

                if (!rackOnline || u.ArrayHealth == MsrArrayHealth.Offline) b.HasOfflineVdev = true;
                else if (u.ArrayHealth == MsrArrayHealth.Degraded) b.HasDegradedVdev = true;
                if (u.FailedDriveCount > 0) b.HasFailedDrive = true;
                if (rackOnline && !inMaint && u.ArrayIsSanFull) b.HasFullVdev = true;
                if (isFormattingVdev)
                {
                    b.HasInitializingVdev = true;
                    b.InitVdevCount++;
                    b.InitProgressSum += u.ArrayRebuildProgress01;
                    b.InitRateSum += u.ArrayRebuildRateGBps;
                }
                else if (u.ArrayHealth == MsrArrayHealth.Rebuilding || u.ArrayRebuildingBayIndex >= 0)
                {
                    b.HasResilveringVdev = true;
                    b.ResilverVdevCount++;
                    b.ResilverProgressSum += u.ArrayRebuildProgress01;
                    b.ResilverRateSum += u.ArrayRebuildRateGBps;
                }
                if (u.IsDraining)
                {
                    b.DrainingVdevCount++;
                    b.DrainingProgressSum += u.MaintenanceDrainProgress01;
                    if (u.ArrayHasPendingPoolMove && string.IsNullOrEmpty(b.PendingPoolMoveDisplay))
                        b.PendingPoolMoveDisplay = MsrStorageArrayMath.FormatPoolDisplayName(u.ArrayPendingPoolMoveTarget);
                }
                if (u.ArrayHostedVolumeCount > 0 || u.ArrayHasMovingVolume || u.ArrayLiveUsedTb > 0.01f || u.ArrayAllocatedTb > 0.01f)
                    b.HasAnyHostedData = true;
                int onlineNonFailedSsds = Math.Max(0, u.SsdCount - u.FailedDriveCount);
                if (u.SsdCount > 0 && onlineNonFailedSsds < MsrStorageArrayMath.GetMinLogicalMembers(b.VdevMode))
                    b.HasUnderWidthVdev = true;
                if (HasServerIssue(mem.Rack, u))
                    b.HasAlert = true;
            }

            // Reconcile displayed pool VDEV topology when all populated non-under-width VDEVs share a single actual mode
            // (e.g., legacy pre-ZFS Stripe pools locked by hosted workloads before conversion, or preview mocks).
            for (int pi = 0; pi < _poolBuckets.Count; pi++)
            {
                PoolBucket b = _poolBuckets[pi];
                int minPolicyWidth = MsrStorageArrayMath.GetMinLogicalMembers(b.VdevMode);
                bool hasEligiblePopulated = false;
                bool uniformDiffMode = true;
                MsrRaidMode firstActualMode = b.VdevMode;
                for (int mi = 0; mi < b.AllPoolMembers.Count; mi++)
                {
                    MsrUnitSnapshot u = b.AllPoolMembers[mi].Unit;
                    int nonFailed = Math.Max(0, u.SsdCount - u.FailedDriveCount);
                    if (nonFailed < minPolicyWidth)
                        continue;
                    if (!hasEligiblePopulated)
                    {
                        hasEligiblePopulated = true;
                        firstActualMode = u.ArrayMode;
                    }
                    else if (u.ArrayMode != firstActualMode)
                    {
                        uniformDiffMode = false;
                        break;
                    }
                }
                if (hasEligiblePopulated && uniformDiffMode && firstActualMode != b.VdevMode)
                {
                    b.VdevMode = firstActualMode;
                    b.HasUnderWidthVdev = false;
                    int effMinWidth = MsrStorageArrayMath.GetMinLogicalMembers(b.VdevMode);
                    for (int mi = 0; mi < b.AllPoolMembers.Count; mi++)
                    {
                        MsrUnitSnapshot u = b.AllPoolMembers[mi].Unit;
                        int nonFailed = Math.Max(0, u.SsdCount - u.FailedDriveCount);
                        if (u.SsdCount > 0 && nonFailed < effMinWidth)
                        {
                            b.HasUnderWidthVdev = true;
                            break;
                        }
                    }
                }
            }

            // Populate filtered visible VDEV rows per pool
            for (int i = 0; i < _filteredMembers.Count; i++)
            {
                MsrGroupMemberSnapshot mem = _filteredMembers[i];
                string pKey = MsrStorageArrayMath.SanitizePoolName(mem.Unit.ArrayPoolName);
                if (_poolBucketLookup.TryGetValue(pKey, out PoolBucket b))
                    b.Members.Add(mem);
            }

            // Populate Stage 2 Replication + Stage 3 HA Redundancy, Disjoint-Host Capacity, and Fault-Domain Telemetry per pool
            for (int pi = 0; pi < _poolBuckets.Count; pi++)
            {
                PoolBucket b = _poolBuckets[pi];
                b.RedundancyMode = MsrHypervisorEngine.GetStoragePoolRedundancyMode(snap.ScopeId, grp.GroupName, b.PoolKey);
                MsrHypervisorEngine.GetStoragePoolReplicationConfig(
                    snap.ScopeId, grp.GroupName, b.PoolKey,
                    out b.ReplicaTargetStored, out b.SnapshotRpoSeconds, out b.AutoFailoverEnabled);
                b.IsReplicaTarget = MsrHypervisorEngine.IsPoolReplicaTarget(snap.ScopeId, grp.GroupName, b.PoolKey);
                b.ReplicationState = MsrHypervisorEngine.FindReplicationState(snap.ScopeId, grp.GroupName, b.PoolKey);

                _domainRackScratch.Clear();
                _domainPowerScratch.Clear();
                int unwired = 0;
                float sumTb = 0f, max1 = 0f, max2 = 0f;
                int activeCnt = 0;

                for (int mi = 0; mi < b.AllPoolMembers.Count; mi++)
                {
                    MsrGroupMemberSnapshot m = b.AllPoolMembers[mi];
                    MsrUnitSnapshot u = m.Unit;
                    bool rackOk = m.Rack == null || (m.Rack.IsOnline && !m.Rack.IsHalted);
                    bool inMaint = u.IsDraining || u.IsInMaintenance;
                    bool isFmt = u.ArrayRebuildingBayIndex == MsrStorageArrayState.VdevFormatInitIndex;
                    if (!rackOk || u.ArrayHealth == MsrArrayHealth.Offline || inMaint) continue;

                    if (m.Rack != null && m.Rack.ReferenceId != 0L)
                        _domainRackScratch.Add(m.Rack.ReferenceId);
                    if (u.PowerFeedIndex > 0)
                        _domainPowerScratch.Add(u.PowerFeedIndex);
                    else
                        unwired++;

                    float effU = u.ArrayUsableTb > 0.01f || isFmt ? u.ArrayUsableTb : u.Specs.StorageTb;
                    if (effU > 0.001f && !isFmt && u.ArrayHealth != MsrArrayHealth.Empty)
                    {
                        activeCnt++;
                        sumTb += effU;
                        if (effU >= max1) { max2 = max1; max1 = effU; }
                        else if (effU > max2) max2 = effU;
                    }
                }

                b.DistinctRackCount = _domainRackScratch.Count;
                b.DistinctWiredPowerFeedCount = _domainPowerScratch.Count;
                b.UnwiredShelfCount = unwired;
                b.HaFaultStatus = MsrStorageHaMirrorMath.EvaluatePoolFaultDomainStatus(
                    b.RedundancyMode, activeCnt, b.DistinctRackCount, b.DistinctWiredPowerFeedCount, unwired);

                if (b.RedundancyMode != MsrStoragePoolRedundancyMode.SingleHostOpenZfs)
                {
                    int rf = MsrStorageHaMirrorMath.GetReplicationFactor(b.RedundancyMode);
                    float effHaTb = MsrStorageHaMirrorMath.ComputePoolEffectiveUsableTb(sumTb, max1, max2, activeCnt, b.RedundancyMode);
                    b.UsableTb = effHaTb;
                    b.ActiveOnlyUsableTb = effHaTb;
                    // On HA pools (RF=2/3), LiveUsedTb, AllocatedTb, AND ReplicaReservedTb are all stored at physical (rf*x) footprint
                    b.LiveTb /= rf;
                    b.ReservedTb /= rf;
                    b.ReplicaReservedTb /= rf;
                }
            }

            // Populate whole Pool-level ZVOL dataset rows (1 unified ZVOL row per contract/R&D in each zpool!)
            PopulatePoolZvolDatasets(snap, grp.GroupName);

            // Link incoming ZFS replication streams onto each Backup Target bucket & sort Backup Targets to the bottom
            for (int pi = 0; pi < _poolBuckets.Count; pi++)
                _poolBuckets[pi].IncomingReplicaSources.Clear();
            for (int pi = 0; pi < _poolBuckets.Count; pi++)
            {
                PoolBucket src = _poolBuckets[pi];
                if (string.IsNullOrEmpty(src.ReplicaTargetStored)) continue;
                string tgtKey = MsrStorageArrayMath.SanitizePoolName(src.ReplicaTargetStored);
                if (_poolBucketLookup.TryGetValue(tgtKey, out PoolBucket tgt) && tgt != src)
                {
                    tgt.IsReplicaTarget = true;
                    tgt.IncomingReplicaSources.Add(src);
                }
            }
            _poolBuckets.Sort((a, b) =>
            {
                int ra = a.IsReplicaTarget ? 2 : (a.IsDefaultPool ? 0 : 1);
                int rb = b.IsReplicaTarget ? 2 : (b.IsDefaultPool ? 0 : 1);
                int c = ra.CompareTo(rb);
                return c != 0 ? c : MsrSiteNetworkConfig.CompareNaturalNames(a.DisplayName, b.DisplayName);
            });

            // Snapshot cluster-wide HA & Replication totals BEFORE active filter prunes non-matching pools
            _clusterHaPoolCount = 0;
            _clusterReplPrimaryCount = 0;
            _clusterReplBackupCount = 0;
            _clusterAwaitingFailoverCount = 0;
            _clusterHaLiveTb = 0f;
            _clusterHaAllocTb = 0f;
            for (int pi = 0; pi < _poolBuckets.Count; pi++)
            {
                PoolBucket pb = _poolBuckets[pi];
                _clusterHaLiveTb += pb.LiveTb;
                _clusterHaAllocTb += pb.ReservedTb;
                if (pb.RedundancyMode != MsrStoragePoolRedundancyMode.SingleHostOpenZfs) _clusterHaPoolCount++;
                if (!string.IsNullOrEmpty(pb.ReplicaTargetStored)) _clusterReplPrimaryCount++;
                if (pb.IsReplicaTarget) _clusterReplBackupCount++;
                if (pb.HasAwaitingReplicaFailover) _clusterAwaitingFailoverCount++;
            }

            if (_filter != StorageFilterKind.All)
            {
                for (int i = _poolBuckets.Count - 1; i >= 0; i--)
                {
                    if (_poolBuckets[i].Members.Count == 0)
                    {
                        _poolBuckets[i].AllPoolMembers.Clear();
                        _poolBuckets[i].Zvols.Clear();
                        _poolBucketPool.Add(_poolBuckets[i]);
                        _poolBuckets.RemoveAt(i);
                    }
                }
            }
        }

        private void PopulatePoolZvolDatasets(MsrNetworkSnapshot snap, string groupName)
        {
            // A dataset split across zpools gets one row per zpool, but still counts as one ZVOL
            _distinctZvolCount = 0;
            List<MsrActiveContract> contracts = MsrHypervisorEngine.GetContractsForSnapshot(snap);
            if (contracts != null)
            {
                for (int ci = 0; ci < contracts.Count; ci++)
                {
                    MsrActiveContract c = contracts[ci];
                    if (c == null || c.VolumeExtents == null || c.VolumeExtents.Count == 0) continue;
                    if (!string.Equals(c.GroupName, groupName, StringComparison.OrdinalIgnoreCase)) continue;

                    bool hasRow = false;
                    for (int pi = 0; pi < _poolBuckets.Count; pi++)
                    {
                        PoolBucket pb = _poolBuckets[pi];
                        float poolWeight = 0f;
                        float moveDoneSum = 0f;
                        float moveTotSum = 0f;
                        float moveRateSum = 0f;
                        bool anyMoving = false;
                        bool anyResync = false;
                        bool anyQuiesced = false;
                        string movingToPoolDisp = null;
                        _vdevCountScratch.Clear();

                        for (int ei = 0; ei < c.VolumeExtents.Count; ei++)
                        {
                            MsrVolumeExtent ext = c.VolumeExtents[ei];
                            MsrGroupMemberSnapshot hostMem = FindStorageMemberByRefId(ext.StorageRefId);
                            if (hostMem == null)
                                continue; // Do not misattribute detached/unassigned server extents onto Default zpool
                            string extPoolKey = MsrStorageArrayMath.SanitizePoolName(hostMem.Unit.ArrayPoolName);
                            if (!string.Equals(extPoolKey, pb.PoolKey, StringComparison.OrdinalIgnoreCase))
                                continue;

                            poolWeight += ext.ShareWeight;
                            _vdevCountScratch.Add(ext.StorageRefId);
                            if (ext.NeedsResync) anyResync = true;
                            if (hostMem != null && hostMem.Unit.IsInMaintenance) anyQuiesced = true;
                            int poolRf = MsrStorageHaMirrorMath.GetReplicationFactor(pb.RedundancyMode);
                            if (poolRf >= 2 && !ext.NeedsResync)
                            {
                                float dirty = Math.Max(0f, ext.PrimaryDirtyGb) + Math.Max(0f, ext.Replica1DirtyGb) + Math.Max(0f, ext.Replica2DirtyGb);
                                if (ext.IsReplicaHealing)
                                {
                                    pb.HealingHaCopyCount++;
                                    pb.HaDirtyGbSum += dirty;
                                }
                                if (ext.Replica1StorageRefId == 0L || (poolRf >= 3 && ext.Replica2StorageRefId == 0L))
                                    pb.MissingHaCopyCount++;
                            }
                            if (ext.IsMoving)
                            {
                                anyMoving = true;
                                moveDoneSum += ext.MoveDoneGb;
                                moveTotSum += Math.Max(0.01f, ext.MoveTotalGb);
                                moveRateSum += ext.LastMoveRateGBps;
                                if (movingToPoolDisp == null && ext.MovingToStorageRefId != 0L)
                                {
                                    MsrGroupMemberSnapshot dstMem = FindStorageMemberByRefId(ext.MovingToStorageRefId);
                                    if (dstMem != null)
                                    {
                                        string dstKey = MsrStorageArrayMath.SanitizePoolName(dstMem.Unit.ArrayPoolName);
                                        if (!string.Equals(dstKey, pb.PoolKey, StringComparison.OrdinalIgnoreCase))
                                            movingToPoolDisp = MsrStorageArrayMath.FormatPoolDisplayName(dstKey);
                                    }
                                }
                            }
                        }

                        if (poolWeight <= 0.001f)
                        {
                            // When all shelves of a Primary pool were dismantled, hostMem is null but an awaiting-failover contract
                            // pinned to pb.PoolKey must still flag pb.HasAwaitingReplicaFailover so Failover UI remains reachable!
                            if (c.AwaitingReplicaFailover && !string.IsNullOrEmpty(c.PreferredStoragePool) &&
                                string.Equals(MsrStorageArrayMath.SanitizePoolName(c.PreferredStoragePool), pb.PoolKey, StringComparison.OrdinalIgnoreCase))
                            {
                                pb.HasAwaitingReplicaFailover = true;
                                pb.HasFaultedOrOfflineWorkload = true;
                            }
                            continue;
                        }

                        if (c.AwaitingReplicaFailover) pb.HasAwaitingReplicaFailover = true;
                        if (anyResync || c.AwaitingReplicaFailover) pb.HasFaultedOrOfflineWorkload = true;

                        float mvProg = moveTotSum > 0.01f ? Mathf.Clamp01(moveDoneSum / moveTotSum) : 0f;
                        pb.HasAnyHostedData = true;
                        if (anyMoving)
                        {
                            pb.MovingZvolCount++;
                            pb.MovingProgressSum += mvProg;
                            pb.MovingRateSum += moveRateSum;
                            if (!string.IsNullOrEmpty(movingToPoolDisp) && string.IsNullOrEmpty(pb.DrainingToPoolDisplay))
                                pb.DrainingToPoolDisplay = movingToPoolDisp;
                        }

                        bool isCompacting = c.ExtraCompactionBurstRemainingSec > 0.05f;
                        if (!isCompacting && c.Vms != null && c.Vms.Count > 0)
                        {
                            float compactingTb = 0f;
                            float totalVmTb = 0f;
                            int compactingVms = 0;
                            for (int vi = 0; vi < c.Vms.Count; vi++)
                            {
                                MsrVmInstance vm = c.Vms[vi];
                                totalVmTb += vm.LiveStorageTb;
                                if (vm.CompactionBurstRemainingSec > 0.05f)
                                {
                                    compactingVms++;
                                    compactingTb += vm.LiveStorageTb;
                                }
                            }
                            isCompacting = compactingVms > 0 && (c.Vms.Count <= 3 || (totalVmTb > 0.01f && compactingTb >= totalVmTb * 0.20f));
                        }

                        pb.Zvols.Add(new PoolZvolRow
                        {
                            IsRdDataset = false,
                            ContractId = c.ContractId,
                            Label = c.Title,
                            PreferredPool = c.PreferredStoragePool ?? string.Empty,
                            ShareInThisPool = Mathf.Clamp01(poolWeight),
                            WrittenTb = c.TotalLiveStorageTb * poolWeight,
                            QuotaTb = c.TotalStorageTb * poolWeight,
                            StripedVdevCount = Math.Max(1, _vdevCountScratch.Count),
                            IsMoving = anyMoving,
                            MoveProgress01 = mvProg,
                            MoveRateGBps = moveRateSum,
                            MovingToPoolDisplay = movingToPoolDisp,
                            NeedsResync = anyResync,
                            AwaitingReplicaFailover = c.AwaitingReplicaFailover,
                            IsQuiesced = anyQuiesced,
                            IsCompacting = isCompacting,
                            WorkloadPhase = c.WorkloadPhase,
                            HostingPath = c.Path
                        });
                        hasRow = true;
                    }
                    if (hasRow) _distinctZvolCount++;
                }
            }

            string scopedKey = MsrHypervisorContext.MakeScopedGroupKey(snap.ScopeId, groupName);
            if (!string.IsNullOrEmpty(scopedKey) &&
                MsrHypervisorContext.RdVolumeExtentsByGroup.TryGetValue(scopedKey, out var rExts) &&
                rExts != null && rExts.Count > 0)
            {
                float rdTb = MsrResearchEngine.GetGroupRdStorageUsedTb(snap.ScopeId, groupName);
                if (rdTb > 0.01f)
                {
                    bool hasRow = false;
                    for (int pi = 0; pi < _poolBuckets.Count; pi++)
                    {
                        PoolBucket pb = _poolBuckets[pi];
                        float poolWeight = 0f;
                        float moveDoneSum = 0f;
                        float moveTotSum = 0f;
                        float moveRateSum = 0f;
                        bool anyMoving = false;
                        string movingToPoolDisp = null;
                        _vdevCountScratch.Clear();

                        for (int ei = 0; ei < rExts.Count; ei++)
                        {
                            MsrVolumeExtent ext = rExts[ei];
                            MsrGroupMemberSnapshot hostMem = FindStorageMemberByRefId(ext.StorageRefId);
                            if (hostMem == null)
                                continue;
                            string extPoolKey = MsrStorageArrayMath.SanitizePoolName(hostMem.Unit.ArrayPoolName);
                            if (!string.Equals(extPoolKey, pb.PoolKey, StringComparison.OrdinalIgnoreCase))
                                continue;

                            poolWeight += ext.ShareWeight;
                            _vdevCountScratch.Add(ext.StorageRefId);
                            if (ext.IsMoving)
                            {
                                anyMoving = true;
                                moveDoneSum += ext.MoveDoneGb;
                                moveTotSum += Math.Max(0.01f, ext.MoveTotalGb);
                                moveRateSum += ext.LastMoveRateGBps;
                                if (movingToPoolDisp == null && ext.MovingToStorageRefId != 0L)
                                {
                                    MsrGroupMemberSnapshot dstMem = FindStorageMemberByRefId(ext.MovingToStorageRefId);
                                    if (dstMem != null)
                                    {
                                        string dstKey = MsrStorageArrayMath.SanitizePoolName(dstMem.Unit.ArrayPoolName);
                                        if (!string.Equals(dstKey, pb.PoolKey, StringComparison.OrdinalIgnoreCase))
                                            movingToPoolDisp = MsrStorageArrayMath.FormatPoolDisplayName(dstKey);
                                    }
                                }
                            }
                        }

                        if (poolWeight <= 0.001f) continue;

                        float mvProg = moveTotSum > 0.01f ? Mathf.Clamp01(moveDoneSum / moveTotSum) : 0f;
                        pb.HasAnyHostedData = true;
                        if (anyMoving)
                        {
                            pb.MovingZvolCount++;
                            pb.MovingProgressSum += mvProg;
                            pb.MovingRateSum += moveRateSum;
                            if (!string.IsNullOrEmpty(movingToPoolDisp) && string.IsNullOrEmpty(pb.DrainingToPoolDisplay))
                                pb.DrainingToPoolDisplay = movingToPoolDisp;
                        }

                        pb.Zvols.Add(new PoolZvolRow
                        {
                            IsRdDataset = true,
                            ContractId = 0,
                            Label = "[R&D] ZFS Scratch Dataset",
                            PreferredPool = MsrHypervisorEngine.GetGroupRdStoragePool(snap.ScopeId, groupName),
                            ShareInThisPool = Mathf.Clamp01(poolWeight),
                            WrittenTb = rdTb * poolWeight,
                            QuotaTb = rdTb * poolWeight,
                            StripedVdevCount = Math.Max(1, _vdevCountScratch.Count),
                            IsMoving = anyMoving,
                            MoveProgress01 = mvProg,
                            MoveRateGBps = moveRateSum,
                            MovingToPoolDisplay = movingToPoolDisp,
                            NeedsResync = false,
                            IsQuiesced = false
                        });
                        hasRow = true;
                    }
                    if (hasRow) _distinctZvolCount++;
                }
            }
        }

        private PoolBucket RentPoolBucket(string poolKey, string displayName, bool isDefault, MsrRaidMode vdevMode)
        {
            PoolBucket b;
            int last = _poolBucketPool.Count - 1;
            if (last >= 0)
            {
                b = _poolBucketPool[last];
                _poolBucketPool.RemoveAt(last);
            }
            else
            {
                b = new PoolBucket();
            }
            b.PoolKey = poolKey ?? string.Empty;
            b.DisplayName = displayName ?? MsrStorageArrayMath.DefaultPoolLabel;
            b.IsDefaultPool = isDefault;
            b.VdevMode = vdevMode;
            b.Members.Clear();
            b.AllPoolMembers.Clear();
            b.Zvols.Clear();
            b.TotalMemberCount = 0;
            b.TotalSsdCount = 0;
            b.OnlineActiveCount = 0;
            b.OnlineActivePopulatedCount = 0;
            b.MaintCount = 0;
            b.UsableTb = 0f;
            b.LiveTb = 0f;
            b.ReservedTb = 0f;
            b.ActiveOnlyUsableTb = 0f;
            b.EffectiveIoGbps = 0f;
            b.LiveIoGbps = 0f;
            b.LiveReadIoGbps = 0f;
            b.LiveWriteIoGbps = 0f;
            b.ActiveTxgFlushGBps = 0f;
            b.WorstDelayMs = 0f;
            b.InitVdevCount = 0;
            b.InitProgressSum = 0f;
            b.InitRateSum = 0f;
            b.ResilverVdevCount = 0;
            b.ResilverProgressSum = 0f;
            b.ResilverRateSum = 0f;
            b.DrainingVdevCount = 0;
            b.DrainingProgressSum = 0f;
            b.PendingPoolMoveDisplay = string.Empty;
            b.MovingZvolCount = 0;
            b.MovingProgressSum = 0f;
            b.MovingRateSum = 0f;
            b.DrainingToPoolDisplay = string.Empty;
            b.HasAnyHostedData = false;
            b.HasOfflineVdev = false;
            b.HasDegradedVdev = false;
            b.HasFailedDrive = false;
            b.HasResilveringVdev = false;
            b.HasInitializingVdev = false;
            b.HasUnderWidthVdev = false;
            b.HasFullVdev = false;
            b.HasAlert = false;
            b.RedundancyMode = MsrStoragePoolRedundancyMode.SingleHostOpenZfs;
            b.ReplicaTargetStored = string.Empty;
            b.SnapshotRpoSeconds = 60;
            b.AutoFailoverEnabled = false;
            b.IsReplicaTarget = false;
            b.ReplicaReservedTb = 0f;
            b.ReplicationState = null;
            b.DistinctRackCount = 0;
            b.DistinctWiredPowerFeedCount = 0;
            b.UnwiredShelfCount = 0;
            b.HaFaultStatus = MsrHaFaultDomainStatus.SingleHost;
            b.HealingHaCopyCount = 0;
            b.MissingHaCopyCount = 0;
            b.HaDirtyGbSum = 0f;
            b.HasAwaitingReplicaFailover = false;
            b.HasFaultedOrOfflineWorkload = false;
            b.IncomingReplicaSources.Clear();
            return b;
        }

        private static bool HasVdevHostedData(MsrUnitSnapshot u)
        {
            if (u == null) return false;
            return u.ArrayLiveUsedTb > 0.01f ||
                   u.ArrayAllocatedTb > 0.01f ||
                   u.ArrayReplicaReservedTb > 0.01f ||
                   u.ArrayHostedVolumeCount > 0 ||
                   u.ArrayHasMovingVolume ||
                   MsrHypervisorEngine.HasStorageAllocatedVolumes(u.ReferenceId);
        }

        private bool CanDrainVdevIntoOwnPool(MsrUnitSnapshot u, out int sibCount, out float sibFreePhysTb)
        {
            sibCount = 0;
            sibFreePhysTb = 0f;
            if (u == null) return false;
            if (u.IsDraining) return true;
            if (u.ArrayReplicaReservedTb > 0.01f || u.ArrayHealth == MsrArrayHealth.Offline) return false;
            string srcPoolKey = MsrStorageArrayMath.SanitizePoolName(u.ArrayPoolName);
            for (int i = 0; i < _storageMembers.Count; i++)
            {
                MsrGroupMemberSnapshot cand = _storageMembers[i];
                MsrUnitSnapshot cu = cand.Unit;
                if (cu == null || cu.ReferenceId == u.ReferenceId) continue;
                if (!string.Equals(MsrStorageArrayMath.SanitizePoolName(cu.ArrayPoolName), srcPoolKey, StringComparison.OrdinalIgnoreCase)) continue;
                if (cand.Rack != null && (!cand.Rack.IsOnline || cand.Rack.IsHalted)) continue;
                if (cu.IsDraining || cu.IsInMaintenance) continue;
                if (cu.ArrayHealth == MsrArrayHealth.Offline ||
                    cu.ArrayRebuildingBayIndex == MsrStorageArrayState.VdevFormatInitIndex) continue;
                float cuUsable = cu.ArrayUsableTb > 0.01f ? cu.ArrayUsableTb : cu.Specs.StorageTb;
                if (cuUsable <= 0.05f) continue;
                sibCount++;
                if (!cu.ArrayIsSanFull)
                    sibFreePhysTb += Mathf.Max(0f, cuUsable * 0.96f - cu.ArrayLiveUsedTb);
            }
            return sibCount > 0 && (u.ArrayLiveUsedTb <= 0.05f || sibFreePhysTb >= u.ArrayLiveUsedTb - 0.05f);
        }

        private static string FormatBatchPoolMoveLabel(string poolLabel, int emptyCnt, int drainCnt, int blockedCnt)
        {
            string skip = blockedCnt > 0 ? $" · {blockedCnt} blocked" : string.Empty;
            if (emptyCnt > 0 && drainCnt > 0)
                return $"{poolLabel} ({emptyCnt} immediate · {drainCnt} after evacuate{skip})";
            if (drainCnt > 0)
                return $"{poolLabel} ({drainCnt} after evacuate{skip})";
            return $"{poolLabel} ({emptyCnt} immediate{skip})";
        }

        private void CollectMovableOrDrainableBatchScopeRefIds(string destPoolKey)
        {
            _batchRefIdScratch.Clear();
            for (int i = 0; i < _batchScopeMembers.Count; i++)
            {
                MsrUnitSnapshot u = _batchScopeMembers[i].Unit;
                if (string.Equals(MsrStorageArrayMath.SanitizePoolName(u.ArrayPoolName), destPoolKey, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!HasVdevHostedData(u) || CanDrainVdevIntoOwnPool(u, out _, out _))
                    _batchRefIdScratch.Add(u.ReferenceId);
            }
        }

        private void CollectBatchScopeRefIds()
        {
            _batchRefIdScratch.Clear();
            for (int i = 0; i < _batchScopeMembers.Count; i++)
                _batchRefIdScratch.Add(_batchScopeMembers[i].Unit.ReferenceId);
        }

        private void CollectEmptyBatchScopeRefIds()
        {
            _batchRefIdScratch.Clear();
            for (int i = 0; i < _batchScopeMembers.Count; i++)
            {
                MsrUnitSnapshot u = _batchScopeMembers[i].Unit;
                if (!HasVdevHostedData(u))
                    _batchRefIdScratch.Add(u.ReferenceId);
            }
        }

        private void PruneStaleSelections()
        {
            if (_selectedStorageRefId != 0L && FindStorageMemberByRefId(_selectedStorageRefId) == null)
                _selectedStorageRefId = 0L;

            if (_selectedBatchIds.Count == 0) return;
            _batchRefIdScratch.Clear();
            foreach (long id in _selectedBatchIds)
            {
                if (FindStorageMemberByRefId(id) == null)
                    _batchRefIdScratch.Add(id);
            }
            for (int i = 0; i < _batchRefIdScratch.Count; i++)
                _selectedBatchIds.Remove(_batchRefIdScratch[i]);
        }

        private MsrGroupMemberSnapshot FindStorageMemberByRefId(long refId)
        {
            if (refId == 0L) return null;
            for (int i = 0; i < _storageMembers.Count; i++)
            {
                if (_storageMembers[i].Unit.ReferenceId == refId)
                    return _storageMembers[i];
            }
            return null;
        }

        private static bool IsShelfInProtectedPool(long scopeId, string groupName, MsrUnitSnapshot u)
        {
            if (u == null) return false;
            string pKey = MsrStorageArrayMath.SanitizePoolName(u.ArrayPoolName);
            if (MsrHypervisorEngine.GetStoragePoolRedundancyMode(scopeId, groupName, pKey) != MsrStoragePoolRedundancyMode.SingleHostOpenZfs)
                return true;
            MsrHypervisorEngine.GetStoragePoolReplicationConfig(scopeId, groupName, pKey, out string tgt, out _, out _);
            if (!string.IsNullOrEmpty(tgt)) return true;
            return MsrHypervisorEngine.IsPoolReplicaTarget(scopeId, groupName, pKey);
        }

        private void BuildFilteredMembers(long scopeId, string groupName)
        {
            _filteredMembers.Clear();
            for (int i = 0; i < _storageMembers.Count; i++)
            {
                MsrGroupMemberSnapshot m = _storageMembers[i];
                MsrUnitSnapshot u = m.Unit;
                bool keep;
                switch (_filter)
                {
                    case StorageFilterKind.StripeOnly:
                        keep = u.ArrayMode == MsrRaidMode.Jbod;
                        break;
                    case StorageFilterKind.Issues:
                        keep = HasServerIssue(m.Rack, u);
                        break;
                    case StorageFilterKind.Maintenance:
                        keep = u.IsDraining || u.IsInMaintenance;
                        break;
                    case StorageFilterKind.Protected:
                        keep = IsShelfInProtectedPool(scopeId, groupName, u);
                        break;
                    default:
                        keep = true;
                        break;
                }
                if (keep)
                    _filteredMembers.Add(m);
            }
        }

        private void BuildRackBuckets(MsrNetworkSnapshot snap)
        {
            for (int i = 0; i < _rackBuckets.Count; i++)
            {
                _rackBuckets[i].Members.Clear();
                _rackBuckets[i].Rack = null;
                _rackBuckets[i].UsableTb = 0f;
                _rackBuckets[i].LiveTb = 0f;
                _rackBuckets[i].ReservedTb = 0f;
                _rackBuckets[i].HasAlert = false;
                _bucketPool.Add(_rackBuckets[i]);
            }
            _rackBuckets.Clear();
            _bucketLookup.Clear();

            for (int r = 0; r < snap.Racks.Count; r++)
            {
                MsrRackSnapshot rk = snap.Racks[r];
                bool hasAny = false;
                for (int m = 0; m < _filteredMembers.Count; m++)
                {
                    if (_filteredMembers[m].Rack != null && _filteredMembers[m].Rack.ReferenceId == rk.ReferenceId)
                    {
                        hasAny = true;
                        break;
                    }
                }
                if (!hasAny) continue;
                RackBucket b = RentBucket(rk);
                _rackBuckets.Add(b);
                _bucketLookup[rk.ReferenceId] = b;
            }

            for (int i = 0; i < _filteredMembers.Count; i++)
            {
                MsrGroupMemberSnapshot mem = _filteredMembers[i];
                if (mem.Rack == null) continue;
                if (!_bucketLookup.TryGetValue(mem.Rack.ReferenceId, out RackBucket b))
                {
                    b = RentBucket(mem.Rack);
                    _rackBuckets.Add(b);
                    _bucketLookup[mem.Rack.ReferenceId] = b;
                }
                b.Members.Add(mem);
                MsrUnitSnapshot u = mem.Unit;
                bool isFmt = u.ArrayRebuildingBayIndex == MsrStorageArrayState.VdevFormatInitIndex;
                float effUsable = u.ArrayUsableTb > 0.01f || u.ArrayHealth == MsrArrayHealth.Offline || isFmt ? u.ArrayUsableTb : u.Specs.StorageTb;
                b.UsableTb += effUsable;
                b.LiveTb += u.ArrayLiveUsedTb;
                b.ReservedTb += u.ArrayAllocatedTb;
                if (HasServerIssue(mem.Rack, u))
                    b.HasAlert = true;
            }
        }

        private RackBucket RentBucket(MsrRackSnapshot rack)
        {
            RackBucket b;
            int last = _bucketPool.Count - 1;
            if (last >= 0)
            {
                b = _bucketPool[last];
                _bucketPool.RemoveAt(last);
            }
            else
            {
                b = new RackBucket();
            }
            b.Rack = rack;
            b.Members.Clear();
            b.UsableTb = 0f;
            b.LiveTb = 0f;
            b.ReservedTb = 0f;
            b.HasAlert = false;
            return b;
        }

        private static bool HasServerIssue(MsrRackSnapshot rack, MsrUnitSnapshot u)
        {
            if (rack != null && (!rack.IsOnline || rack.IsHalted || rack.ChassisTempC >= 45f))
                return true;
            float effU = u.ArrayUsableTb > 0.01f ? u.ArrayUsableTb : u.Specs.StorageTb;
            bool overCow = effU > 0.01f && (u.ArrayLiveUsedTb / effU) >= MsrStorageArrayMath.ZfsCowOptimalCeilingFrac;
            return u.ArrayHealth == MsrArrayHealth.Offline ||
                   u.ArrayHealth == MsrArrayHealth.Degraded ||
                   u.ArrayHealth == MsrArrayHealth.Rebuilding ||
                   u.ArrayRebuildingBayIndex >= 0 ||
                   u.ArrayIsSanFull ||
                   u.ArrayIsSanHigh ||
                   overCow ||
                   u.FailedDriveCount > 0 ||
                   u.WarnDriveCount > 0 ||
                   u.ArrayEvictedFailedBayMask != 0 ||
                   (u.ArraySanIoDelayMs + u.ArraySanReplicationDelayMs) > 6f;
        }

        private int CountHealthyBaysFromSnapshot(MsrUnitSnapshot u)
        {
            int count = 0;
            for (int b = 0; b < 8; b++)
            {
                MsrSlotSnapshot ss = b < u.Slots.Count ? u.Slots[b] : null;
                bool occ = ss != null && ss.IsOccupied;
                bool ok = occ && ss.SmartHealthPct > 0 && ss.BayRole != MsrBayRole.EvictedFailed && ss.BayRole != MsrBayRole.Failed;
                _bayOccScratch[b] = occ;
                _bayHealthyScratch[b] = ok;
                _bayTierScratch[b] = occ ? (byte)ss.InstalledTier : (byte)0;
                if (ok) count++;
            }
            return count;
        }

        private static (string text, Vector4 color, string hint) ResolveArrayRowStatus(MsrRackSnapshot rack, MsrUnitSnapshot u, bool withHint = false)
        {
            if (rack != null && (!rack.IsOnline || rack.IsHalted))
            {
                (string rst, Vector4 rcol) = MsrConsoleFormatters.GetRackStatus(rack);
                return (rst, rcol, "Its rack has no power or stopped because of heat.");
            }
            if (u.IsDraining)
            {
                if (u.ArrayHasPendingPoolMove)
                {
                    return ($"DRAINING {u.MaintenanceDrainProgress01 * 100f:F0}%", MsrImGuiStyle.AccentCyan,
                        !withHint ? null : $"Evacuating extents to sibling VDEVs in this zpool, then attaching to '{MsrStorageArrayMath.FormatPoolDisplayName(u.ArrayPendingPoolMoveTarget)}'. 'Cancel' aborts.");
                }
                return ($"DRAINING {u.MaintenanceDrainProgress01 * 100f:F0}%", MsrImGuiStyle.AccentCyan,
                    "Evacuating live extents onto sibling VDEVs before taking this VDEV offline (maint).");
            }
            if (u.IsInMaintenance)
                return ("MAINT", MsrImGuiStyle.StatusWarn,
                    u.ArrayHostedVolumeCount > 0
                        ? "Offline (maint): hosted ZVOLs are quiesced. Use 'Evacuate', or swap SSDs and bring 'Online'."
                        : "Offline (maint) & empty: safe to swap SSDs or dismantle the 2U chassis.");
            if (u.ArrayHealth == MsrArrayHealth.Offline)
                return ("FAULTED", MsrImGuiStyle.StatusErr, "VDEV faulted — parity tolerance exceeded. Replace failed SSDs, then resync affected ZVOLs.");
            if (u.ArrayHealth == MsrArrayHealth.Rebuilding || u.ArrayRebuildingBayIndex >= 0)
            {
                if (u.ArrayRebuildingBayIndex == MsrStorageArrayState.VdevFormatInitIndex)
                    return ($"INIT {u.ArrayRebuildProgress01 * 100f:F0}%", MsrImGuiStyle.AccentCyan,
                        "Initializing VDEV parity geometry & metadata. Accepts ZVOLs once initialization reaches 100%.");
                return ($"RESILVER {u.ArrayRebuildProgress01 * 100f:F0}%", MsrImGuiStyle.AccentCyan,
                    !withHint ? null
                        : u.ArrayRebuildingBayIndex == MsrStorageArrayState.ParityInitRebuildIndex
                            ? "Building parity metadata for existing live blocks."
                            : $"Resilvering replacement SSD in bay {u.ArrayRebuildingBayIndex + 1} (VDEV remains online).");
            }
            // Drive faults rank above FULL: the red capacity meter already shows a full VDEV, nothing else names a failed SSD
            if (u.ArrayHealth == MsrArrayHealth.Degraded)
                return ("DEGRADED", u.ArrayIsSanFull ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn,
                    u.ArrayIsSanFull
                        ? "Parity degraded and 100% full: replace the failed SSD first, then add a VDEV."
                        : "Parity degraded: replace the failed SSD or assign a standby Hot Spare.");
            if (u.FailedDriveCount > 0)
                return ("SSD FAULT",
                    u.ArrayIsSanFull ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn,
                    u.ArrayIsSanFull
                        ? "Failed SSD seated and VDEV 100% full: replace the failed SSD first, then add a VDEV."
                        : "Failed SSD (0% SMART): pull and replace to resilver.");
            if (u.ArrayIsSanFull)
                return ("FULL", MsrImGuiStyle.StatusErr, "VDEV 100% full (ENOSPC): add a VDEV to the zpool or evacuate/migrate ZVOLs.");
            if (rack != null && rack.ThermalStatus == MsrThermalStatus.Throttling)
                return ("THROTTLE", MsrImGuiStyle.StatusWarn, "Host rack is thermally throttling — improve cooling.");
            if (u.WarnDriveCount > 0)
                return ("SMART WARN", MsrImGuiStyle.StatusWarn, !withHint ? null : $"SSD nearing end-of-life ({u.WorstDriveHealthPct}% SMART) — proactive swap resilvers 1.5x faster.");
            if (u.SsdCount == 0)
                return ("EMPTY", MsrImGuiStyle.TextMuted, "0 NVMe SSDs seated in the 8 bays.");

            float effU = u.ArrayUsableTb > 0.01f ? u.ArrayUsableTb : u.Specs.StorageTb;
            if (effU > 0.01f && (u.ArrayLiveUsedTb / effU) >= MsrStorageArrayMath.ZfsCowOptimalCeilingFrac)
                return ("COW >80%", MsrImGuiStyle.StatusWarn, "Exceeds 80% Copy-on-Write metaslab ceiling (elevated write latency): add a VDEV or migrate ZVOLs.");
            if (u.ArrayHasMovingVolume)
                return ("MIGRATING", MsrImGuiStyle.AccentCyan, "Live ZVOL extents are migrating to or from this VDEV.");
            return ("ONLINE", MsrImGuiStyle.StatusOk, null);
        }
    }
}
