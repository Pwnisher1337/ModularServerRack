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
            Maintenance = 3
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
            public bool IsQuiesced;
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
            public bool HasResilveringVdev;
            public bool HasInitializingVdev;
            public bool HasUnderWidthVdev;
            public bool HasAlert;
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

        private static readonly MsrRaidMode[] _zfsPoolModes =
        {
            MsrRaidMode.Raid5,  // RAIDZ1 (Default)
            MsrRaidMode.Raid6,  // RAIDZ2
            MsrRaidMode.Raid10, // Mirrors
            MsrRaidMode.Jbod    // Stripe
        };

        private readonly List<MsrGroupMemberSnapshot> _storageMembers = new List<MsrGroupMemberSnapshot>(24);
        private readonly List<MsrGroupMemberSnapshot> _filteredMembers = new List<MsrGroupMemberSnapshot>(24);
        private readonly List<MsrGroupMemberSnapshot> _batchScopeMembers = new List<MsrGroupMemberSnapshot>(24);
        private readonly List<MsrGroupMemberSnapshot> _healthySiblings = new List<MsrGroupMemberSnapshot>(16);
        private readonly HashSet<long> _selectedBatchIds = new HashSet<long>();
        private readonly HashSet<long> _vdevCountScratch = new HashSet<long>();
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
        private int _totalDefinedPoolCount = 1;
        private int _pendingOpenDrainPoolIdx = -1;
        private string _pendingCreatedToast;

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
            _pendingCreatedToast = null;
            _groupMode = StorageGroupMode.ByPool;
            _filter = StorageFilterKind.All;
            _scrollToDrawerPending = false;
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
            if (!string.Equals(_lastGroupName, groupName ?? string.Empty, StringComparison.OrdinalIgnoreCase))
            {
                _selectedBatchIds.Clear();
                _collapsedPoolKeys.Clear();
                _filter = StorageFilterKind.All;
            }
            _lastGroupName = groupName ?? string.Empty;
            _selectedStorageRefId = storageRefId;
            _scrollToDrawerPending = storageRefId != 0L && !MsrUiRuntime.IsPreviewMode;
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
                feedback.Show(_pendingCreatedToast, 4.2f, MsrImGuiStyle.StatusOk);
                _pendingCreatedToast = null;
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

            if (ctx.ViewOnly && ctx.ZpoolCreatePopup.IsOpen)
                ctx.ZpoolCreatePopup.Close();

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
            int highCowCount = 0;
            int initVdevCount = 0;

            for (int i = 0; i < _storageMembers.Count; i++)
            {
                MsrGroupMemberSnapshot m = _storageMembers[i];
                MsrUnitSnapshot u = m.Unit;
                if (u.ArraySanIoDelayMs > worstDelay) worstDelay = u.ArraySanIoDelayMs;
                sumLiveIo += u.ArrayLiveIoGbps;
                sumArrayLiveTb += u.ArrayLiveUsedTb;
                sumArrayAllocTb += u.ArrayAllocatedTb;
                totalSsdCount += u.SsdCount;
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

            // Use actual on-disk VDEV written TB so lost NEEDS RESYNC contracts never falsely inflate physical fill > 100%
            float dispLiveTb = _storageMembers.Count > 0 ? sumArrayLiveTb : alloc.LiveTotalStorageTb;
            float dispAllocTb = _storageMembers.Count > 0 ? sumArrayAllocTb : alloc.CommittedStorageTb;
            float clusterPhysFrac = grp.OnlineStorageTb > 0.01f ? (dispLiveTb / grp.OnlineStorageTb) : 0f;
            bool overReserved = virtCapTb > 0.05f && dispAllocTb > virtCapTb + 0.1f;

            RebuildKnownCustomPools(snap, grp);

            // Section header badge
            string hdrBadge;
            Vector4 hdrBadgeCol;
            if (grp.OfflineArrayCount > 0)
            {
                hdrBadge = "VDEV FAULTED";
                hdrBadgeCol = MsrImGuiStyle.StatusErr;
            }
            else if (initVdevCount > 0)
            {
                hdrBadge = "INITIALIZING";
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
            else if (maintCount > 0 && grp.OnlineActiveStorageCount == 0)
            {
                hdrBadge = "IN MAINTENANCE";
                hdrBadgeCol = MsrImGuiStyle.StatusWarn;
            }
            else if (clusterPhysFrac >= MsrStorageArrayMath.ZfsCowOptimalCeilingFrac || highCowCount > 0)
            {
                hdrBadge = clusterPhysFrac >= MsrStorageArrayMath.ZfsCowWarnCeilingFrac ? "CRITICAL LOW SLACK" : "LOW CoW HEADROOM";
                hdrBadgeCol = clusterPhysFrac >= MsrStorageArrayMath.ZfsCowWarnCeilingFrac ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.StatusWarn;
            }
            else if (overReserved)
            {
                hdrBadge = "OVER-RESERVED";
                hdrBadgeCol = MsrImGuiStyle.StatusWarn;
            }
            else if (grp.HasUnprotectedJbodOnly)
            {
                hdrBadge = "UNPROTECTED STRIPE";
                hdrBadgeCol = MsrImGuiStyle.StatusWarn;
            }
            else if (grp.ProtectedStorageCount > 0)
            {
                hdrBadge = "ZFS PROTECTED";
                hdrBadgeCol = MsrImGuiStyle.StatusOk;
            }
            else
            {
                hdrBadge = "EMPTY ZPOOL";
                hdrBadgeCol = MsrImGuiStyle.TextMuted;
            }

            string hdrSub = maintCount > 0
                ? $"{grp.OnlineActiveStorageCount}/{grp.StorageCount} active VDEVs · {maintCount} in maint · {totalSsdCount} SSDs · {MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)} usable · {grp.OnlineStorageThroughputGbps:F1} GB/s"
                : $"{grp.OnlineStorageCount}/{grp.StorageCount} online VDEVs · {totalSsdCount} SSDs · {MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)} usable · {grp.OnlineStorageThroughputGbps:F1} GB/s";

            MsrImGuiWidgets.BadgedSectionHeader(
                $"OPENZFS STORAGE POOLS — '{grp.GroupName}' ({_storageMembers.Count} VDEVs)",
                hdrSub,
                hdrBadge,
                hdrBadgeCol,
                null,
                MsrImGuiStyle.UnitStorage);
            ImGui.Spacing();

            if (_storageMembers.Count == 0)
            {
                MsrImGuiWidgets.InfoBox(
                    "VeNoStorageNodesBox",
                    $"No 2U VDEV Storage Shelves assigned to '{grp.GroupName}'",
                    "Assign at least one 2U Storage Server with populated NVMe SSDs — it automatically joins Default zpool as a RAIDZ1 VDEV.",
                    MsrImGuiStyle.TextSecondary,
                    badgeText: "EMPTY ZPOOL",
                    drawFooter: !ctx.ViewOnly ? (Action)(() =>
                    {
                        if (MsrImGuiWidgets.Button("+ Assign 2U VDEV Shelf...##VeEmptyAddStor", MsrImGuiStyle.ToneOk))
                            ctx.HardwareAssignPopup.OpenForCluster(snap, grp.GroupName, MsrAssignTypeFilter.Storage);
                    }) : null);
                return;
            }

            if (_filter == StorageFilterKind.StripeOnly && stripeOnlyCount == 0) _filter = StorageFilterKind.All;
            else if (_filter == StorageFilterKind.Issues && issueCount == 0) _filter = StorageFilterKind.All;
            else if (_filter == StorageFilterKind.Maintenance && maintCount == 0) _filter = StorageFilterKind.All;

            BuildFilteredMembers();
            BuildPoolBuckets(snap, grp);
            BuildRackBuckets(snap);

            int totalZvolCount = 0;
            for (int i = 0; i < _poolBuckets.Count; i++)
                totalZvolCount += _poolBuckets[i].Zvols.Count;

            // 4-Card OpenZFS KPI Strip
            string healthSub = grp.OfflineArrayCount > 0 ? $"{grp.OfflineArrayCount} faulted VDEV — swap SSDs!"
                             : initVdevCount > 0 ? $"{initVdevCount} formatting VDEV(s)"
                             : grp.RebuildingArrayCount > 0 ? $"{grp.RebuildingArrayCount} resilvering live blocks"
                             : grp.DegradedArrayCount > 0 ? $"{grp.DegradedArrayCount} degraded — swap SSD"
                             : grp.EvictedDriveCount > 0 ? $"{grp.EvictedDriveCount} evicted SSD to pull"
                             : maintCount > 0 ? $"{maintCount} VDEV(s) in maintenance"
                             : grp.HasUnprotectedJbodOnly ? "0-parity Stripe risk"
                             : $"{_totalDefinedPoolCount} zpool{(_totalDefinedPoolCount == 1 ? "" : "s")} · Parity / mirror healthy";
            Vector4 healthCol = grp.OfflineArrayCount > 0 ? MsrImGuiStyle.StatusErr
                              : (grp.DegradedArrayCount > 0 || grp.HasUnprotectedJbodOnly || grp.EvictedDriveCount > 0) ? MsrImGuiStyle.StatusWarn
                              : (initVdevCount > 0 || grp.RebuildingArrayCount > 0) ? MsrImGuiStyle.AccentCyan
                              : MsrImGuiStyle.StatusOk;

            bool effFull = alloc.IsSanFull;
            bool effHigh = !effFull && (alloc.IsSanHigh || clusterPhysFrac >= MsrStorageArrayMath.ZfsCowOptimalCeilingFrac || highCowCount > 0);
            for (int i = 0; i < _storageMembers.Count; i++)
            {
                if (_storageMembers[i].Unit.ArrayIsSanFull) effFull = true;
                else if (_storageMembers[i].Unit.ArrayIsSanHigh) effHigh = true;
            }
            float physPct = Mathf.Clamp(clusterPhysFrac * 100f, 0f, 999f);
            string capSub = effFull
                ? $"ZPOOL FULL ({physPct:F0}%) · Add VDEV!"
                : overReserved
                    ? $"{physPct:F0}% live · OVER-RES ({dispAllocTb:F0}/{virtCapTb:F0} TB)"
                    : effHigh
                        ? $"{physPct:F0}% live (>80% CoW) · Add VDEV"
                        : $"{physPct:F0}% live · Res {dispAllocTb:F0}/{virtCapTb:F0} TB";
            Vector4 capCol = effFull ? MsrImGuiStyle.StatusErr
                           : (effHigh || overReserved) ? MsrImGuiStyle.StatusWarn
                           : MsrImGuiStyle.AccentCyan;

            Vector4 ioCol = worstDelay > 15f ? MsrImGuiStyle.StatusErr : worstDelay > 3f ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusOk;
            string ioSub = worstDelay > 0.1f
                ? (effHigh ? $"Worst +{worstDelay:F0} ms (CoW / I/O wait)" : $"Worst +{worstDelay:F0} ms queue wait")
                : "0 ms · CoW first-fit optimal";

            string volSub = movingServerCount > 0
                ? $"Rebalancing across {movingServerCount} VDEV(s)"
                : $"Striped across {grp.OnlineActiveStorageCount} active VDEV{(grp.OnlineActiveStorageCount == 1 ? "" : "s")}";
            Vector4 volCol = movingServerCount > 0 ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.UnitStorage;

            bool showSelectionFooter = !ctx.ViewOnly && _storageMembers.Count > 0;
            float footerH = showSelectionFooter ? (MsrImGuiWidgets.FrameHeight + 18f) : 0f;
            float scrollBodyH = showSelectionFooter
                ? Mathf.Max(180f, ImGui.GetContentRegionAvail().y - footerH - 6f)
                : 0f;

            bool openedBody = !showSelectionFooter || ImGui.BeginChild("##VeStorBodyScroll", new Vector2(0f, scrollBodyH), false);
            if (openedBody)
            {
                MsrImGuiWidgets.KpiStrip(
                    new MsrKpiItem("VDEV HEALTH", $"{grp.ProtectedStorageCount}/{grp.OnlineStorageCount} Protected", healthSub, healthCol),
                    new MsrKpiItem("WRITTEN / USABLE", $"{MsrHardwareSpecs.FormatStorageTb(dispLiveTb)} / {MsrHardwareSpecs.FormatStorageTb(grp.OnlineStorageTb)}", capSub, capCol),
                    new MsrKpiItem("ZFS THROUGHPUT", $"{sumLiveIo:F1} / {grp.OnlineStorageThroughputGbps:F1} GB/s", ioSub, ioCol),
                    new MsrKpiItem("ZVOL DATASETS", $"{totalZvolCount} ZVOL{(totalZvolCount == 1 ? "" : "s")}", volSub, volCol));

                ImGui.Spacing();

                // Grouping (By zpool / Flat / By Rack) + Filter Chips + '+ New zpool' + Expand/Collapse
                DrawGroupingAndFilterToolbar(ctx, snap, anchorRack, grp, stripeOnlyCount, issueCount, maintCount, ref feedback);

                ImGui.Spacing();

                // OpenZFS Pools / Flat VDEVs / By Rack (with inline 8-Bay NVMe Drawer right under the owning pool/rack!)
                bool drewDrawerInline = false;
                if (_filteredMembers.Count == 0 && _filter != StorageFilterKind.All)
                {
                    if (MsrKit.DataTableEmpty(
                            "No VDEV Shelves match active filter",
                            "Switch back to 'All' to view every 2U VDEV Storage Shelf in this cluster.",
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
            if (showSelectionFooter)
            {
                ImGui.EndChild();
                ImGui.Spacing();
                DrawSelectionActionFooter(ctx, snap, anchorRack, grp, thin, ref feedback);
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
            int stripeOnlyCount,
            int issueCount,
            int maintCount,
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

            bool showNewPool = !ctx.ViewOnly;
            bool showExpCol = (_groupMode == StorageGroupMode.ByPool && _poolBuckets.Count >= 2) ||
                              (_groupMode == StorageGroupMode.ByRack && _rackBuckets.Count >= 2);
            if (!showNewPool && !showExpCol) return;

            string newPoolLbl = $"+ New zpool##VeStorNewPool_{grp.GroupName}";
            string expLbl = $"Expand All##VeStorExp_{grp.GroupName}";
            string colLbl = $"Collapse All##VeStorCol_{grp.GroupName}";

            float rightW = 0f;
            if (showNewPool) rightW += MsrImGuiWidgets.MeasureButtonWidth(newPoolLbl);
            if (showExpCol)
            {
                if (rightW > 0f) rightW += sp;
                rightW += MsrImGuiWidgets.MeasureButtonWidth(expLbl) + sp + MsrImGuiWidgets.MeasureButtonWidth(colLbl);
            }

            if (ImGui.GetContentRegionAvail().x >= rightW + 14f)
            {
                ImGui.SameLine();
                MsrImGuiWidgets.AlignRight(rightW + 4f, minGap: 8f);
            }

            bool drewRight = false;
            if (showNewPool)
            {
                if (ctx.ControlButton(newPoolLbl, MsrImGuiStyle.ToneOk))
                {
                    OpenCreateZpoolModal(ctx, snap, grp, _selectedBatchIds.Count > 0 ? _selectedBatchIds : null);
                }
                if (ImGui.IsItemHovered())
                {
                    string hint = _selectedBatchIds.Count > 0
                        ? $"Open the Create OpenZFS Pool dialog (pre-selecting empty checked VDEV shelves)."
                        : "Open the Create OpenZFS Pool dialog to configure pool name, VDEV topology, and optional empty VDEV shelves.";
                    MsrImGuiWidgets.SetHoverHint(hint, MsrHintTone.Info, "ZFS POOL");
                }
                drewRight = true;
            }

            if (showExpCol)
            {
                if (drewRight) ImGui.SameLine(0f, sp);
                if (MsrImGuiWidgets.Button(expLbl, MsrImGuiStyle.ToneDark))
                {
                    if (_groupMode == StorageGroupMode.ByPool) _collapsedPoolKeys.Clear();
                    else _collapsedRackIds.Clear();
                }
                ImGui.SameLine(0f, sp);
                if (MsrImGuiWidgets.Button(colLbl, MsrImGuiStyle.ToneDark))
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
                        ? $"Created ZFS Pool '{createdPool}' with {enrolledCnt} empty VDEV Shelf(s)."
                        : $"Created empty ZFS Pool '{createdPool}'.";
                });
        }

        // =====================================================================
        // DOCKED BOTTOM SELECTION ACTION FOOTER (Pinned, Zero Shift, Cleanly Grouped)
        // =====================================================================
        private static void DrawFooterVerticalDivider(float padX = 10f)
        {
            ImGui.SameLine(0f, padX);
            Vector2 p = ImGui.GetCursorScreenPos();
            float h = MsrImGuiWidgets.FrameHeight;
            ImGui.GetWindowDrawList().AddLine(
                new Vector2(p.x, p.y + 3f),
                new Vector2(p.x, p.y + h - 3f),
                MsrImGuiStyle.WithAlpha(MsrImGuiStyle.Border, 0.75f),
                1.0f);
            ImGui.Dummy(new Vector2(1f, h));
            ImGui.SameLine(0f, padX);
        }

        private void DrawSelectionActionFooter(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrRack12U anchorRack,
            MsrGroupSnapshot grp,
            float thinRatio,
            ref MsrTimedBanner feedback)
        {
            _batchScopeMembers.Clear();
            for (int i = 0; i < _filteredMembers.Count; i++)
            {
                if (_selectedBatchIds.Contains(_filteredMembers[i].Unit.ReferenceId))
                    _batchScopeMembers.Add(_filteredMembers[i]);
            }

            int scopeCount = _batchScopeMembers.Count;
            bool hasChecked = scopeCount > 0;

            int autoSpareEligible = 0;
            int clearSpareEligible = 0;
            int drainEligible = 0;
            int resumeEligible = 0;
            int emptyMovableCount = 0;
            int drainMoveEligibleCount = 0;
            int blockedNoRoomCount = 0;
            float selectedUsableTb = 0f;
            float selectedWrittenTb = 0f;

            for (int i = 0; i < scopeCount; i++)
            {
                MsrUnitSnapshot u = _batchScopeMembers[i].Unit;
                CountHealthyBaysFromSnapshot(u);

                float effU = u.ArrayUsableTb > 0.01f ? u.ArrayUsableTb : u.Specs.StorageTb;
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
                else
                    blockedNoRoomCount++;
            }

            int totalMovableCount = emptyMovableCount + drainMoveEligibleCount;
            bool canMoveAnyToPool = hasChecked && totalMovableCount > 0;
            bool canEditSpares = hasChecked && (autoSpareEligible > 0 || clearSpareEligible > 0);

            MsrTimedBanner localFeedback = feedback;
            Vector4 barAccent = hasChecked ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.BorderSubtle;
            Vector4 barBorder = hasChecked ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.BorderSubtle;
            bool batchDrainHovered = false;

            const string selAllLbl = "Select All##BatchSelAll";
            const string deselLbl = "Deselect##BatchSelClr";
            const string sparesBtnLbl = "Hot Spares v##BatchSparesBtn";
            const string drainBtnLbl = "Drain##BatchDrain";
            const string resumeBtnLbl = "Resume##BatchResume";
            const string poolBtnLbl = "Move to zpool... v##BatchPoolBtn";
            const string sparesPopId = "##VeStorBatchSparesPop";
            const string poolPopId = "##VeStorBatchPoolPop";

            MsrImGuiWidgets.FramedCard(
                $"VeStorSelectionFooter_{grp.GroupName}",
                MsrImGuiStyle.CardBg,
                barBorder,
                barAccent,
                3.5f,
                padR =>
                {
                    float rowAvailW = Mathf.Max(220f, ImGui.GetContentRegionAvail().x - padR);
                    Vector2 rowOrigin = ImGui.GetCursorScreenPos();
                    const float btnGap = 5f;
                    const float divGap = 10f;
                    const float divTotalW = divGap * 2f + 1f;

                    // Pre-measure right-aligned action cluster so all buttons stay pinned at exact coordinates (0px shift!)
                    float sparesW = MsrImGuiWidgets.MeasureButtonWidth(sparesBtnLbl);
                    float drainW = MsrImGuiWidgets.MeasureButtonWidth(drainBtnLbl);
                    float resumeW = MsrImGuiWidgets.MeasureButtonWidth(resumeBtnLbl);
                    float poolW = MsrImGuiWidgets.MeasureButtonWidth(poolBtnLbl);
                    float rightClusterW = sparesW + divTotalW + drainW + btnGap + resumeW + divTotalW + poolW;

                    // --- LEFT CLUSTER: Selection Scope ([Select All] [Deselect]) + Live Selected Telemetry ---
                    bool allVisibleSelected = _filteredMembers.Count > 0 && scopeCount == _filteredMembers.Count;
                    if (allVisibleSelected || _filteredMembers.Count == 0) ImGui.BeginDisabled(true);
                    if (MsrImGuiWidgets.Button(selAllLbl, MsrImGuiStyle.ToneDark) && !allVisibleSelected)
                    {
                        for (int i = 0; i < _filteredMembers.Count; i++)
                            _selectedBatchIds.Add(_filteredMembers[i].Unit.ReferenceId);
                    }
                    if (allVisibleSelected || _filteredMembers.Count == 0) ImGui.EndDisabled();
                    if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                        MsrImGuiWidgets.SetHoverHint($"Select all {_filteredMembers.Count} visible 2U VDEV Shelf(s).", MsrHintTone.Info, "SELECTION");

                    ImGui.SameLine(0f, btnGap);
                    if (!hasChecked) ImGui.BeginDisabled(true);
                    if (MsrImGuiWidgets.Button(deselLbl, MsrImGuiStyle.ToneDark) && hasChecked)
                        _selectedBatchIds.Clear();
                    if (!hasChecked) ImGui.EndDisabled();
                    if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                        MsrImGuiWidgets.SetHoverHint("Clear current VDEV shelf selection.", MsrHintTone.Info, "SELECTION");

                    DrawFooterVerticalDivider(divGap);

                    float rightStartX = rowOrigin.x + Mathf.Max(0f, rowAvailW - rightClusterW);
                    float summaryBudgetW = Mathf.Max(60f, rightStartX - ImGui.GetCursorScreenPos().x - 12f);

                    MsrKit.CellAlignText();
                    if (!hasChecked)
                    {
                        MsrImGuiWidgets.TextEllipsis(
                            MsrImGuiStyle.TextMuted,
                            "0 selected · Check shelves above",
                            summaryBudgetW);
                    }
                    else
                    {
                        string countPart = $"{scopeCount} selected";
                        string detailPart = $" · {MsrHardwareSpecs.FormatStorageTb(selectedUsableTb)} ({MsrHardwareSpecs.FormatStorageTb(selectedWrittenTb)} used)";
                        float countW = ImGui.CalcTextSize(countPart).x;
                        MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.AccentCyan, countPart, summaryBudgetW);
                        if (summaryBudgetW - countW > 48f)
                        {
                            ImGui.SameLine(0f, 0f);
                            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, detailPart, summaryBudgetW - countW);
                        }
                    }

                    // --- RIGHT CLUSTER: Cleanly Grouped Actions (Hardware Spares | Maintenance | ZPool Assignment) ---
                    ImGui.SetCursorScreenPos(new Vector2(rightStartX, rowOrigin.y));

                    // Group 1: Hot Spares dropdown (no duplicate 'Clear' button!)
                    if (!canEditSpares) ImGui.BeginDisabled(true);
                    if (ctx.ControlButton(sparesBtnLbl, MsrImGuiStyle.ToneDark) && canEditSpares)
                        ImGui.OpenPopup(sparesPopId);
                    if (!canEditSpares) ImGui.EndDisabled();
                    if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    {
                        string spTip = !hasChecked
                            ? "Check 1+ VDEV shelf checkboxes to assign or release standby Hot Spares."
                            : canEditSpares
                                ? $"Standby Hot Spare actions ({autoSpareEligible} eligible to assign, {clearSpareEligible} active to release)."
                                : "No selected RAIDZ/Mirror VDEV is eligible to assign or release a Hot Spare.";
                        MsrImGuiWidgets.SetHoverHint(spTip, MsrHintTone.Info, "HOT SPARES");
                    }

                    if (ImGui.BeginPopup(sparesPopId))
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, $"STANDBY HOT SPARES ({scopeCount} SELECTED)");
                        ImGui.Separator();

                        if (autoSpareEligible == 0) ImGui.BeginDisabled(true);
                        if (ImGui.Selectable($"Assign Auto Hot Spare ({autoSpareEligible} eligible)##bsp_auto", false) && autoSpareEligible > 0)
                        {
                            CollectBatchScopeRefIds();
                            DispatchBatchStorageOp(
                                ctx, anchorRack, MsrBatchStorageOp.AutoAssignHotSpare, 0, _batchRefIdScratch,
                                $"Assigned standby Hot Spare on {autoSpareEligible} VDEV Shelf(s).",
                                MsrImGuiStyle.AccentCyan, ref localFeedback);
                            ImGui.CloseCurrentPopup();
                        }
                        if (autoSpareEligible == 0) ImGui.EndDisabled();
                        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                            MsrImGuiWidgets.SetHoverHint("Reserves 1 healthy SSD per eligible shelf as a 0-wear standby spare that auto-promotes & resilvers on failure.", MsrHintTone.Info, "HOT SPARE");

                        if (clearSpareEligible == 0) ImGui.BeginDisabled(true);
                        if (ImGui.Selectable($"Release Hot Spares to pool ({clearSpareEligible} active)##bsp_rel", false) && clearSpareEligible > 0)
                        {
                            CollectBatchScopeRefIds();
                            DispatchBatchStorageOp(
                                ctx, anchorRack, MsrBatchStorageOp.ClearHotSpares, 0, _batchRefIdScratch,
                                $"Released standby Hot Spares on {clearSpareEligible} VDEV Shelf(s).",
                                MsrImGuiStyle.AccentCyan, ref localFeedback);
                            ImGui.CloseCurrentPopup();
                        }
                        if (clearSpareEligible == 0) ImGui.EndDisabled();
                        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                            MsrImGuiWidgets.SetHoverHint("Returns standby Hot Spare drives back to usable ZFS pool capacity.", MsrHintTone.Info, "HOT SPARE");

                        ImGui.EndPopup();
                    }

                    DrawFooterVerticalDivider(divGap);

                    // Group 2: Maintenance (Drain / Resume — calm dark slate when inactive, colored only when actionable!)
                    if (drainEligible == 0) ImGui.BeginDisabled(true);
                    if (ctx.ControlButton(drainBtnLbl, drainEligible > 0 ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark) && drainEligible > 0)
                    {
                        CollectBatchScopeRefIds();
                        DispatchBatchStorageOp(
                            ctx, anchorRack, MsrBatchStorageOp.SetMaintenance, 1, _batchRefIdScratch,
                            $"Draining {drainEligible} VDEV Shelf(s) into Maintenance Mode.",
                            MsrImGuiStyle.AccentCyan, ref localFeedback);
                    }
                    if (drainEligible == 0)
                    {
                        ImGui.EndDisabled();
                        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                        {
                            MsrImGuiWidgets.SetHoverHint(
                                hasChecked ? "Selected VDEV(s) are already draining or in Maintenance Mode." : "Check 1+ VDEV shelves to evacuate blocks to sibling VDEVs & enter Maintenance Mode.",
                                MsrHintTone.Info, "VDEV DRAIN");
                        }
                    }
                    else if (ImGui.IsItemHovered())
                    {
                        batchDrainHovered = true;
                        MsrImGuiWidgets.SetHoverHint(
                            $"Evacuate blocks to sibling VDEVs in their owning zpool & enter Maintenance Mode on {drainEligible} selected shelf(s).",
                            MsrHintTone.Info, "VDEV DRAIN");
                    }

                    ImGui.SameLine(0f, btnGap);
                    if (resumeEligible == 0) ImGui.BeginDisabled(true);
                    if (ctx.ControlButton(resumeBtnLbl, resumeEligible > 0 ? MsrImGuiStyle.ToneOk : MsrImGuiStyle.ToneDark) && resumeEligible > 0)
                    {
                        CollectBatchScopeRefIds();
                        DispatchBatchStorageOp(
                            ctx, anchorRack, MsrBatchStorageOp.SetMaintenance, 0, _batchRefIdScratch,
                            $"Exited Maintenance Mode on {resumeEligible} VDEV Shelf(s).",
                            MsrImGuiStyle.StatusOk, ref localFeedback);
                    }
                    if (resumeEligible == 0) ImGui.EndDisabled();
                    if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    {
                        MsrImGuiWidgets.SetHoverHint(
                            resumeEligible > 0
                                ? $"Exit Maintenance Mode on {resumeEligible} selected VDEV Shelf(s)."
                                : "No selected VDEV is currently draining or in Maintenance Mode.",
                            MsrHintTone.Info, "MAINT");
                    }

                    DrawFooterVerticalDivider(divGap);

                    // Group 3: Primary ZPool Assignment ('Move to zpool... v' popup button)
                    if (!canMoveAnyToPool) ImGui.BeginDisabled(true);
                    if (ctx.ControlButton(poolBtnLbl, canMoveAnyToPool ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneDark) && canMoveAnyToPool)
                        ImGui.OpenPopup(poolPopId);
                    if (!canMoveAnyToPool) ImGui.EndDisabled();
                    if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    {
                        string poolTip = !hasChecked
                            ? "Check 1+ VDEV shelf checkboxes to move empty shelves (or Drain & Move populated shelves) into another zpool."
                            : totalMovableCount == 0
                                ? $"Locked: {blockedNoRoomCount} selected VDEV(s) hold data with no sibling headroom in their current zpool — use 'Drain...' on the zpool header instead."
                                : drainMoveEligibleCount > 0
                                    ? $"Move {emptyMovableCount} empty / Drain & Move {drainMoveEligibleCount} populated VDEV(s) into another OpenZFS Pool."
                                    : $"Move {emptyMovableCount} empty VDEV Shelf(s) into another OpenZFS Pool.";
                        MsrImGuiWidgets.SetHoverHint(poolTip, hasChecked && totalMovableCount == 0 ? MsrHintTone.Warn : MsrHintTone.Info, "ZPOOL");
                    }

                    if (ImGui.BeginPopup(poolPopId))
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, $"MOVE / DRAIN & MOVE ({totalMovableCount} OF {scopeCount} ELIGIBLE)");
                        ImGui.Separator();

                        int emptyNotDefaultCnt = 0;
                        int drainNotDefaultCnt = 0;
                        for (int i = 0; i < scopeCount; i++)
                        {
                            MsrUnitSnapshot su = _batchScopeMembers[i].Unit;
                            if (MsrStorageArrayMath.IsDefaultPoolName(su.ArrayPoolName)) continue;
                            if (!HasVdevHostedData(su)) emptyNotDefaultCnt++;
                            else if (CanDrainVdevIntoOwnPool(su, out _, out _)) drainNotDefaultCnt++;
                        }
                        bool allDefault = (emptyNotDefaultCnt + drainNotDefaultCnt) == 0;
                        string defItemLbl = allDefault
                            ? $"{MsrStorageArrayMath.DefaultPoolLabel} (already here)##bp_def"
                            : FormatBatchPoolMoveLabel(MsrStorageArrayMath.DefaultPoolLabel, emptyNotDefaultCnt, drainNotDefaultCnt, blockedNoRoomCount) + "##bp_def";
                        if (allDefault) ImGui.BeginDisabled(true);
                        if (ImGui.Selectable(defItemLbl, false) && !allDefault)
                        {
                            CollectMovableOrDrainableBatchScopeRefIds(string.Empty);
                            MsrRaidMode defTopo = MsrHypervisorEngine.GetStoragePoolVdevMode(snap.ScopeId, grp.GroupName, string.Empty);
                            MsrStoragePoolOp op = drainNotDefaultCnt > 0
                                ? MsrStoragePoolOp.DrainAndMoveServersToPool
                                : MsrStoragePoolOp.AssignServersToPool;
                            string msg = drainNotDefaultCnt > 0
                                ? $"Draining {drainNotDefaultCnt} VDEV(s) in current zpool -> auto-moving to {MsrStorageArrayMath.DefaultPoolLabel}."
                                : $"Moved {emptyNotDefaultCnt} empty VDEV Shelf(s) into {MsrStorageArrayMath.DefaultPoolLabel}.";
                            DispatchStoragePoolOp(
                                ctx, snap, anchorRack, grp.GroupName,
                                op, string.Empty, defTopo, _batchRefIdScratch, 0, msg, MsrImGuiStyle.AccentCyan, ref localFeedback);
                            ImGui.CloseCurrentPopup();
                        }
                        if (allDefault) ImGui.EndDisabled();

                        for (int pi = 0; pi < _knownCustomPools.Count; pi++)
                        {
                            string cPool = _knownCustomPools[pi];
                            int emptyNotInThisCnt = 0;
                            int drainNotInThisCnt = 0;
                            for (int i = 0; i < scopeCount; i++)
                            {
                                MsrUnitSnapshot su = _batchScopeMembers[i].Unit;
                                if (string.Equals(MsrStorageArrayMath.SanitizePoolName(su.ArrayPoolName), cPool, StringComparison.OrdinalIgnoreCase))
                                    continue;
                                if (!HasVdevHostedData(su)) emptyNotInThisCnt++;
                                else if (CanDrainVdevIntoOwnPool(su, out _, out _)) drainNotInThisCnt++;
                            }
                            bool allInThis = (emptyNotInThisCnt + drainNotInThisCnt) == 0;
                            string pItemLbl = allInThis
                                ? $"{cPool} (already here)##bp_c_{pi}"
                                : FormatBatchPoolMoveLabel(cPool, emptyNotInThisCnt, drainNotInThisCnt, blockedNoRoomCount) + $"##bp_c_{pi}";
                            if (allInThis) ImGui.BeginDisabled(true);
                            if (ImGui.Selectable(pItemLbl, false) && !allInThis)
                            {
                                CollectMovableOrDrainableBatchScopeRefIds(cPool);
                                MsrRaidMode pTopo = MsrHypervisorEngine.GetStoragePoolVdevMode(snap.ScopeId, grp.GroupName, cPool);
                                MsrStoragePoolOp op = drainNotInThisCnt > 0
                                    ? MsrStoragePoolOp.DrainAndMoveServersToPool
                                    : MsrStoragePoolOp.AssignServersToPool;
                                string msg = drainNotInThisCnt > 0
                                    ? $"Draining {drainNotInThisCnt} VDEV(s) in current zpool -> auto-moving to ZFS Pool '{cPool}'."
                                    : $"Moved {emptyNotInThisCnt} empty VDEV Shelf(s) into ZFS Pool '{cPool}'.";
                                DispatchStoragePoolOp(
                                    ctx, snap, anchorRack, grp.GroupName,
                                    op, cPool, pTopo, _batchRefIdScratch, 0, msg, MsrImGuiStyle.AccentCyan, ref localFeedback);
                                ImGui.CloseCurrentPopup();
                            }
                            if (allInThis) ImGui.EndDisabled();
                        }

                        ImGui.Separator();
                        string newLbl = drainMoveEligibleCount > 0 && emptyMovableCount == 0
                            ? $"+ New zpool (Drain & Move {drainMoveEligibleCount} VDEV{(drainMoveEligibleCount == 1 ? "" : "s")})...##bp_new"
                            : $"+ New zpool from {totalMovableCount} VDEV{(totalMovableCount == 1 ? "" : "s")}...##bp_new";
                        if (ImGui.Selectable(newLbl, false))
                        {
                            OpenCreateZpoolModal(ctx, snap, grp, _selectedBatchIds);
                            ImGui.CloseCurrentPopup();
                        }
                        ImGui.EndPopup();
                    }
                });

            if (batchDrainHovered)
                _currHoveredBatchDrain = true;
            feedback = localFeedback;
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

            for (int b = 0; b < _poolBuckets.Count; b++)
            {
                PoolBucket bucket = _poolBuckets[b];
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
                            $"ZFS Pool '{bucket.DisplayName}' has 0 enrolled VDEV Shelves",
                            "Check 2U shelves in another pool and choose 'Move to zpool...', or switch to 'By Rack' and click 'Pool Rack' to combine an entire rack.");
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

                        if (bucket.Zvols.Count > 0)
                        {
                            DrawPoolZvolsSection(ctx, snap, anchorRack, grp, bucket, b, ref feedback);
                        }
                        else if (bucket.TotalMemberCount > 0)
                        {
                            ImGui.Spacing();
                            string emptyZvolNote = bucket.HasInitializingVdev
                                ? "0 ZVOL datasets stored — VDEV initialization in progress (ready for workloads at 100%)."
                                : bucket.IsDefaultPool
                                    ? "0 ZVOL datasets stored — zpool is empty (ready to change VDEV topology or host workloads)."
                                    : "0 ZVOL datasets stored — zpool is empty (ready to change VDEV topology, host workloads, or dissolve).";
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
            float physFrac = bucket.UsableTb > 0.01f ? (bucket.LiveTb / bucket.UsableTb) : 0f;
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
            Vector4 accentCol;
            if (bucket.HasOfflineVdev)
            {
                badgeTxt = "VDEV FAULTED";
                accentCol = MsrImGuiStyle.StatusErr;
            }
            else if (drainWouldOverflow)
            {
                badgeTxt = isIncomingPoolDrainPreview ? "INCOMING EXCEEDS POOL!" : "DRAIN EXCEEDS POOL!";
                accentCol = MsrImGuiStyle.StatusErr;
            }
            else if (bucket.HasInitializingVdev)
            {
                float initPct = bucket.InitVdevCount > 0 ? (bucket.InitProgressSum / bucket.InitVdevCount) * 100f : 0f;
                badgeTxt = $"INITIALIZING {initPct:F0}%";
                accentCol = MsrImGuiStyle.AccentCyan;
            }
            else if (bucket.MovingZvolCount > 0 && !string.IsNullOrEmpty(bucket.DrainingToPoolDisplay))
            {
                float movPct = (bucket.MovingProgressSum / bucket.MovingZvolCount) * 100f;
                badgeTxt = $"DRAINING -> {bucket.DrainingToPoolDisplay} ({movPct:F0}%)";
                accentCol = MsrImGuiStyle.AccentCyan;
            }
            else if (bucket.HasDegradedVdev)
            {
                badgeTxt = "DEGRADED";
                accentCol = MsrImGuiStyle.StatusWarn;
            }
            else if (bucket.HasResilveringVdev)
            {
                badgeTxt = "RESILVERING";
                accentCol = MsrImGuiStyle.AccentCyan;
            }
            else if (bucket.HasFullVdev)
            {
                badgeTxt = "VDEV FULL";
                accentCol = MsrImGuiStyle.StatusErr;
            }
            else if (critCow)
            {
                badgeTxt = "CRITICAL >92%";
                accentCol = MsrImGuiStyle.StatusErr;
            }
            else if (highCow)
            {
                badgeTxt = "LOW SLACK >80%";
                accentCol = MsrImGuiStyle.StatusWarn;
            }
            else if (overReserved)
            {
                badgeTxt = "OVER-RESERVED";
                accentCol = MsrImGuiStyle.StatusWarn;
            }
            else if (bucket.TotalMemberCount == 0)
            {
                badgeTxt = "NO VDEVS";
                accentCol = MsrImGuiStyle.TextMuted;
            }
            else if (bucket.OnlineActiveCount == 0 && bucket.MaintCount > 0)
            {
                badgeTxt = "IN MAINT";
                accentCol = MsrImGuiStyle.StatusWarn;
            }
            else if (bucket.VdevMode == MsrRaidMode.Jbod)
            {
                badgeTxt = "0-PARITY STRIPE";
                accentCol = MsrImGuiStyle.StatusWarn;
            }
            else if (bucket.HasUnderWidthVdev)
            {
                badgeTxt = "UNDER-WIDTH";
                accentCol = MsrImGuiStyle.StatusWarn;
            }
            else
            {
                badgeTxt = "HEALTHY";
                accentCol = MsrImGuiStyle.StatusOk;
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
                    bool showDrainPoolBtn = _poolBuckets.Count > 1;
                    bool showRebalBtn = bucket.OnlineActivePopulatedCount >= 2;
                    string topoBtnTxt = bucket.HasAnyHostedData ? $"{topoShort} [Locked] v" : $"{topoShort} v";
                    string topoPopId = $"##zp_topo_pop_{poolIdx}";
                    string drainPopId = $"##zp_drain_pop_{poolIdx}";
                    string morePopId = $"##zp_more_pop_{poolIdx}";

                    // Fixed 4-button right-side controls (NEVER pops buttons in/out horizontally!)
                    float rightBtnsW = 0f;
                    if (!ctx.ViewOnly)
                    {
                        rightBtnsW += MsrImGuiWidgets.MeasureButtonWidth(topoBtnTxt);
                        rightBtnsW += 6f + MsrImGuiWidgets.MeasureButtonWidth("Rebalance");
                        rightBtnsW += 6f + MsrImGuiWidgets.MeasureButtonWidth("Drain...");
                        rightBtnsW += 6f + MsrImGuiWidgets.MeasureButtonWidth("...");
                    }

                    // Left side: Collapse toggle + ZPOOL NAME + Status Pill + Interactive VDEV Health Chiclets + Meta
                    string chev = localCollapsed ? ">" : "v";
                    if (MsrNav.GhostButton($"{chev} {bucket.DisplayName.ToUpperInvariant()}##zp_tog_{poolIdx}", active: !localCollapsed, hoverTone: MsrTone.Brand))
                        localCollapsed = !localCollapsed;
                    if (ImGui.IsItemHovered())
                    {
                        MsrImGuiWidgets.SetHoverHint(
                            localCollapsed ? $"Expand '{bucket.DisplayName}' VDEV shelves & ZVOL datasets." : $"Collapse '{bucket.DisplayName}'.",
                            MsrHintTone.Info, "ZPOOL");
                    }

                    ImGui.SameLine(0f, 8f);
                    MsrImGuiWidgets.Badge(badgeTxt, accentCol);

                    if (bucket.AllPoolMembers.Count > 0)
                    {
                        ImGui.SameLine(0f, 10f);
                        long clickedVdev = DrawPoolVdevChiclets(bucket);
                        if (clickedVdev != 0L)
                            jumpToVdevId = clickedVdev;
                    }

                    ImGui.SameLine(0f, 10f);
                    MsrKit.CellAlignText();
                    MsrImGuiWidgets.TextColored(
                        MsrImGuiStyle.TextMuted,
                        $"{bucket.TotalMemberCount} VDEV{(bucket.TotalMemberCount == 1 ? "" : "s")} · {bucket.TotalSsdCount} SSDs · {bucket.Zvols.Count} ZVOL{(bucket.Zvols.Count == 1 ? "" : "s")}");

                    // Right side: [Topology v] [Rebalance] [Drain...] [...]
                    if (!ctx.ViewOnly)
                    {
                        if (availW > rightBtnsW + 300f)
                        {
                            ImGui.SameLine();
                            MsrImGuiWidgets.AlignRight(rightBtnsW + padR, minGap: 8f);
                        }
                        else
                        {
                            ImGui.Spacing();
                        }

                        // 1. Topology & Format Popover Button
                        MsrButtonTone topoBtnTone = bucket.HasAnyHostedData
                            ? MsrImGuiStyle.ToneDark
                            : (bucket.VdevMode == MsrRaidMode.Jbod ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.TonePrimary);
                        if (ctx.ControlButton($"{topoBtnTxt}##zptopobtn_{poolIdx}", topoBtnTone))
                        {
                            ImGui.OpenPopup(topoPopId);
                        }
                        if (ImGui.IsItemHovered())
                        {
                            string topoHint = bucket.HasAnyHostedData
                                ? $"Current VDEV topology: {topoShort} (locked while hosting {Math.Max(1, bucket.Zvols.Count)} ZVOL dataset(s)). Click to inspect topologies or drain."
                                : $"Current VDEV topology: {topoShort} (zpool is empty — click to reformat VDEVs as RAIDZ1, RAIDZ2, Mirrors, or Stripe).";
                            MsrImGuiWidgets.SetHoverHint(topoHint, bucket.HasAnyHostedData ? MsrHintTone.Warn : MsrHintTone.Info, "VDEV TOPOLOGY");
                        }

                        if (ImGui.BeginPopup(topoPopId))
                        {
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentCyan, $"VDEV TOPOLOGY — '{bucket.DisplayName.ToUpperInvariant()}'");
                            if (bucket.HasAnyHostedData)
                            {
                                MsrImGuiWidgets.TextColored(
                                    MsrImGuiStyle.StatusWarn,
                                    $"LOCKED: Hosting {Math.Max(1, bucket.Zvols.Count)} ZVOL(s) ({MsrHardwareSpecs.FormatStorageTb(bucket.LiveTb)} written) — Drain zpool first to reformat.");
                                ImGui.Spacing();
                                if (showDrainPoolBtn)
                                {
                                    if (MsrImGuiWidgets.Button($"Drain '{bucket.DisplayName}' to another zpool...##zptopo_godrain_{poolIdx}", MsrImGuiStyle.ToneOrange))
                                    {
                                        _pendingOpenDrainPoolIdx = poolIdx;
                                        ImGui.CloseCurrentPopup();
                                    }
                                }
                                else
                                {
                                    if (MsrImGuiWidgets.Button("+ Create 2nd zpool to Drain into...##zptopo_newp", MsrImGuiStyle.ToneOk))
                                    {
                                        OpenCreateZpoolModal(ctx, snap, grp, preselectRefIds: null);
                                        ImGui.CloseCurrentPopup();
                                    }
                                }
                            }
                            else
                            {
                                MsrImGuiWidgets.TextColored(
                                    MsrImGuiStyle.StatusOk,
                                    "Empty zpool — select a VDEV layout to initialize (offline while formatting):");
                            }

                            ImGui.Separator();
                            ImGui.Spacing();

                            for (int mi = 0; mi < _zfsPoolModes.Length; mi++)
                            {
                                MsrRaidMode candMode = _zfsPoolModes[mi];
                                bool isCurMode = bucket.VdevMode == candMode;
                                string modeLbl = MsrStorageArrayMath.FormatRaidModeShort(candMode);
                                float projPoolTb = EstimateProjectedPoolUsableTb(bucket, candMode);
                                float estSec = EstimatePoolFormatSeconds(bucket, candMode);
                                string specTag = candMode == MsrRaidMode.Raid5 ? "1-SSD tol · 1.30x amp"
                                               : candMode == MsrRaidMode.Raid6 ? "2-SSD tol · 1.50x amp"
                                               : candMode == MsrRaidMode.Raid10 ? "1/pair · fastest IOPS"
                                               : "0-parity · 100% raw";
                                string timeTag = !isCurMode && estSec > 0.5f ? $" · ~{estSec:F0}s init" : string.Empty;
                                string curTag = isCurMode ? " (Current)" : string.Empty;
                                string rowLbl = $"{modeLbl,-7}  {MsrHardwareSpecs.FormatStorageTb(projPoolTb),7} usable  ·  {specTag}{timeTag}{curTag}##zptopo_opt_{poolIdx}_{mi}";

                                bool disabled = !isCurMode && bucket.HasAnyHostedData;
                                if (disabled) ImGui.BeginDisabled(true);
                                if (ImGui.Selectable(rowLbl, isCurMode) && !isCurMode && !disabled)
                                {
                                    DispatchStoragePoolOp(
                                        ctx, snap, anchorRack, grp.GroupName,
                                        MsrStoragePoolOp.SetPoolTopology,
                                        bucket.PoolKey,
                                        candMode,
                                        null,
                                        0,
                                        $"Initializing '{bucket.DisplayName}' VDEV(s) as {modeLbl} ({MsrHardwareSpecs.FormatStorageTb(projPoolTb)} usable once formatted).",
                                        MsrImGuiStyle.AccentCyan,
                                        ref localFeedback);
                                    ImGui.CloseCurrentPopup();
                                }
                                if (disabled) ImGui.EndDisabled();
                            }
                            ImGui.EndPopup();
                        }

                        // 2. Rebalance button (fixed slot — disabled when < 2 active populated VDEVs)
                        ImGui.SameLine(0f, 6f);
                        if (!showRebalBtn) ImGui.BeginDisabled(true);
                        if (ctx.ControlButton($"Rebalance##zpreb_{poolIdx}", MsrImGuiStyle.ToneDark) && showRebalBtn)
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
                        if (!showRebalBtn) ImGui.EndDisabled();
                        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                        {
                            MsrImGuiWidgets.SetHoverHint(
                                showRebalBtn
                                    ? $"Evenly distribute & equalize ZVOL stripes across all {bucket.OnlineActivePopulatedCount} active VDEV shelves in '{bucket.DisplayName}' (0 ms VM lag)."
                                    : $"Requires at least 2 active online VDEV shelves in '{bucket.DisplayName}' to rebalance stripes.",
                                MsrHintTone.Info, "ZFS REBALANCE");
                        }

                        // 3. Drain ZPool -> ZPool button & Destination Picker (fixed slot — never pops in/out!)
                        ImGui.SameLine(0f, 6f);
                        bool hasDrainable = showDrainPoolBtn && bucket.HasAnyHostedData;
                        if (!hasDrainable) ImGui.BeginDisabled(true);
                        if (ctx.ControlButton($"Drain...##zpdrn_{poolIdx}", MsrImGuiStyle.ToneOrange) && hasDrainable)
                            ImGui.OpenPopup(drainPopId);
                        if (!hasDrainable)
                        {
                            ImGui.EndDisabled();
                            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                            {
                                string disTip = !showDrainPoolBtn
                                    ? "Create a 2nd zpool (+ New zpool) to drain workloads into."
                                    : $"0 ZVOL datasets stored in '{bucket.DisplayName}'.";
                                MsrImGuiWidgets.SetHoverHint(disTip, MsrHintTone.Info, "DRAIN ZPOOL");
                            }
                        }
                        else if (ImGui.IsItemHovered())
                        {
                            MsrImGuiWidgets.SetHoverHint(
                                $"Live-evacuate all {Math.Max(1, bucket.Zvols.Count)} ZVOL dataset(s) ({MsrHardwareSpecs.FormatStorageTb(bucket.LiveTb)} written) from '{bucket.DisplayName}' into another ZFS Pool with 0 downtime.",
                                MsrHintTone.Info, "DRAIN ZPOOL");
                        }

                        if (_pendingOpenDrainPoolIdx == poolIdx)
                        {
                            _pendingOpenDrainPoolIdx = -1;
                            if (hasDrainable)
                                ImGui.OpenPopup(drainPopId);
                        }

                        if (ImGui.BeginPopup(drainPopId))
                        {
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentOrange, $"DRAIN '{bucket.DisplayName.ToUpperInvariant()}' -> DESTINATION ZPOOL");
                            MsrImGuiWidgets.TextColored(
                                MsrImGuiStyle.TextMuted,
                                $"Live ZFS send/recv of {Math.Max(1, bucket.Zvols.Count)} ZVOL(s) ({MsrHardwareSpecs.FormatStorageTb(bucket.LiveTb)} written) · 0 downtime");
                            ImGui.Separator();
                            ImGui.Spacing();

                            for (int di = 0; di < _poolBuckets.Count; di++)
                            {
                                PoolBucket dst = _poolBuckets[di];
                                if (string.Equals(dst.PoolKey, bucket.PoolKey, StringComparison.OrdinalIgnoreCase))
                                    continue;

                                float dstFreePhys = Mathf.Max(0f, dst.ActiveOnlyUsableTb - dst.LiveTb);
                                float postFill = dst.ActiveOnlyUsableTb > 0.01f
                                    ? ((dst.LiveTb + bucket.LiveTb) / dst.ActiveOnlyUsableTb)
                                    : (bucket.LiveTb > 0.01f ? 2f : 0f);
                                bool dstHasVdevs = dst.OnlineActivePopulatedCount > 0;
                                bool fits = dstHasVdevs && (bucket.LiveTb <= 0.05f || (dstFreePhys >= bucket.LiveTb - 0.05f && postFill <= 0.985f));
                                string dstTopo = MsrStorageArrayMath.FormatRaidModeShort(dst.VdevMode);
                                string statusTag = !dstHasVdevs
                                    ? (dst.HasInitializingVdev ? "Initializing VDEVs..." : "No active VDEVs")
                                    : !fits
                                        ? $"Only {MsrHardwareSpecs.FormatStorageTb(dstFreePhys)} free"
                                        : postFill >= MsrStorageArrayMath.ZfsCowOptimalCeilingFrac
                                            ? $"-> {postFill * 100f:F0}% CoW Warn · {MsrHardwareSpecs.FormatStorageTb(dstFreePhys)} free"
                                            : $"-> {postFill * 100f:F0}% fill · {MsrHardwareSpecs.FormatStorageTb(dstFreePhys)} free";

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
                                        $"Draining '{bucket.DisplayName}' -> '{dst.DisplayName}' ({Math.Max(1, bucket.Zvols.Count)} ZVOLs · {MsrHardwareSpecs.FormatStorageTb(bucket.LiveTb)}).",
                                        MsrImGuiStyle.AccentCyan,
                                        ref localFeedback,
                                        destPoolName: dst.PoolKey);
                                    ImGui.CloseCurrentPopup();
                                }
                                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                                {
                                    _currHoveredDrainDstPoolKey = dst.PoolKey;
                                    _currHoveredDrainAddLiveTb = bucket.LiveTb;
                                }
                                if (!fits) ImGui.EndDisabled();
                            }

                            ImGui.EndPopup();
                        }

                        // 4. Overflow '...' Pool Actions Menu (Select Pool VDEVs, Auto Hot Spares, Dissolve)
                        ImGui.SameLine(0f, 6f);
                        if (MsrImGuiWidgets.Button($"...##zpmore_{poolIdx}", MsrImGuiStyle.ToneDark))
                            ImGui.OpenPopup(morePopId);
                        if (ImGui.IsItemHovered())
                            MsrImGuiWidgets.SetHoverHint($"Pool actions for '{bucket.DisplayName}' (Select VDEVs, Auto-Spares, Dissolve).", MsrHintTone.Info, "ZPOOL");

                        if (ImGui.BeginPopup(morePopId))
                        {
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
                                bool canDissolve = !bucket.HasAnyHostedData;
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
                                        $"Dissolved ZFS Pool '{bucket.DisplayName}' — empty VDEV shelves returned to {MsrStorageArrayMath.DefaultPoolLabel}.",
                                        MsrImGuiStyle.AccentCyan,
                                        ref localFeedback);
                                }
                                ImGui.PopStyleColor();
                                if (!canDissolve)
                                {
                                    ImGui.EndDisabled();
                                    if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                                        MsrImGuiWidgets.SetHoverHint($"Locked: '{bucket.DisplayName}' still hosts ZVOL data — click 'Drain...' to migrate datasets before dissolving.", MsrHintTone.Warn, "DISSOLVE");
                                }
                            }
                            ImGui.EndPopup();
                        }
                    }

                    // Row 2 (Fixed-Height 3-Gauge Strip — NEVER adds or removes Row 3, ZERO vertical layout shift!)
                    if (bucket.TotalMemberCount > 0)
                    {
                        ImGui.Spacing();
                        float fullBarRowW = Mathf.Max(260f, ImGui.GetContentRegionAvail().x - padR);
                        float gapW = 14f;
                        float usableW = Mathf.Max(180f, fullBarRowW - gapW * 2f);
                        float capBarW = Mathf.Floor(usableW * 0.46f);
                        float ioBarW = Mathf.Floor(usableW * 0.27f);
                        float actBarW = Mathf.Max(90f, usableW - capBarW - ioBarW);

                        Vector2 rowOrigin = ImGui.GetCursorScreenPos();

                        string capRight = projDrainPhysFrac >= 0f
                            ? (isIncomingPoolDrainPreview
                                ? (drainWouldOverflow
                                    ? $"INCOMING -> >100% ({MsrHardwareSpecs.FormatStorageTb(previewLiveTb)} / {MsrHardwareSpecs.FormatStorageTb(bucket.ActiveOnlyUsableTb)})!"
                                    : $"INCOMING -> {projDrainPhysFrac * 100f:F0}% ({MsrHardwareSpecs.FormatStorageTb(previewLiveTb)} / {MsrHardwareSpecs.FormatStorageTb(bucket.ActiveOnlyUsableTb)})")
                                : (drainWouldOverflow
                                    ? $"DRAIN -> >100% ({MsrHardwareSpecs.FormatStorageTb(bucket.LiveTb)} / {MsrHardwareSpecs.FormatStorageTb(remActiveUsableTb)})!"
                                    : $"DRAIN -> {projDrainPhysFrac * 100f:F0}% ({MsrHardwareSpecs.FormatStorageTb(bucket.LiveTb)} / {MsrHardwareSpecs.FormatStorageTb(remActiveUsableTb)})"))
                            : $"{MsrHardwareSpecs.FormatStorageTb(bucket.LiveTb)} / {MsrHardwareSpecs.FormatStorageTb(bucket.UsableTb)} ({physFrac * 100f:F0}%) · Res {MsrHardwareSpecs.FormatStorageTb(bucket.ReservedTb)}";
                        string capTip =
                            $"ZFS Pool Written: {MsrHardwareSpecs.FormatStorageTb(bucket.LiveTb)} / {MsrHardwareSpecs.FormatStorageTb(bucket.UsableTb)} ({physFrac * 100f:F1}%)\n" +
                            $"Reserved ZVOL Quota: {MsrHardwareSpecs.FormatStorageTb(bucket.ReservedTb)} / {MsrHardwareSpecs.FormatStorageTb(bucket.UsableTb * effThin)} ({MsrHypervisorEngine.FormatSanThinRatioShort(effThin)})\n" +
                            "80% Tick Line: OpenZFS Copy-on-Write metaslab safe ceiling (keep solid fill left of tick for 0 ms CoW block-allocation delay; add a 2U VDEV shelf when Amber!).";

                        Vector4 capFillCol = (critCow || drainWouldOverflow) ? MsrImGuiStyle.StatusErr
                                           : (highCow || overReserved) ? MsrImGuiStyle.StatusWarn
                                           : MsrImGuiStyle.AccentCyan;

                        DrawPoolHeaderGauge(
                            $"##zp_cap_{poolIdx}",
                            rowOrigin,
                            capBarW,
                            "ZFS CAPACITY & QUOTA",
                            capRight,
                            physFrac,
                            resPhysFrac,
                            MsrStorageArrayMath.ZfsCowOptimalCeilingFrac,
                            capFillCol,
                            overReserved,
                            projDrainPhysFrac,
                            drainWouldOverflow,
                            capTip);

                        float ioFrac = bucket.EffectiveIoGbps > 0.01f ? (bucket.LiveIoGbps / bucket.EffectiveIoGbps) : 0f;
                        string waitTxt = bucket.WorstDelayMs > 0.1f ? $"+{bucket.WorstDelayMs:F0} ms" : "0 ms";
                        string ioRight = $"{bucket.LiveIoGbps:F1} / {bucket.EffectiveIoGbps:F1} GB/s · {waitTxt}";
                        Vector4 ioFillCol = (ioFrac >= 0.95f || bucket.WorstDelayMs > 15f) ? MsrImGuiStyle.StatusErr
                                          : (ioFrac > 0.75f || bucket.WorstDelayMs > 2f) ? MsrImGuiStyle.StatusWarn
                                          : MsrImGuiStyle.StatusOk;
                        string ioTip =
                            $"ZFS Pool Live I/O: {bucket.LiveIoGbps:F2} / {bucket.EffectiveIoGbps:F2} GB/s ({ioFrac * 100f:F0}%)\n" +
                            $"Worst VDEV Wait: {waitTxt}\n" +
                            "75% Tick Line: NVMe queue zero-delay knee (0 ms I/O queue wait below 75% utilization).";

                        DrawPoolHeaderGauge(
                            $"##zp_io_{poolIdx}",
                            new Vector2(rowOrigin.x + capBarW + gapW, rowOrigin.y),
                            ioBarW,
                            "POOL I/O",
                            ioRight,
                            ioFrac,
                            0f,
                            0.75f,
                            ioFillCol,
                            overReserved: false,
                            projDrainFrac: -1f,
                            projOverflow: false,
                            ioTip);

                        // Gauge 3: Always-present ZFS Task Activity gauge (Initialization / Transfer / VDEV Drain / Resilver / Idle)
                        string actLeft;
                        string actRight;
                        float actFrac;
                        Vector4 actCol;
                        Vector4 actLeftCol;
                        Vector4 actRightCol;
                        string actTip;

                        if (bucket.HasInitializingVdev && bucket.InitVdevCount > 0)
                        {
                            actFrac = Mathf.Clamp01(bucket.InitProgressSum / bucket.InitVdevCount);
                            string rateStr = bucket.InitRateSum > 0.01f ? $" · {bucket.InitRateSum:F1} GB/s" : string.Empty;
                            actLeft = $"ZFS INIT ({bucket.InitVdevCount})";
                            actRight = $"{actFrac * 100f:F0}%{rateStr}";
                            actCol = MsrImGuiStyle.AccentCyan;
                            actLeftCol = MsrImGuiStyle.AccentCyan;
                            actRightCol = MsrImGuiStyle.TextPrimary;
                            actTip = $"OpenZFS VDEV Initialization: formatting {bucket.InitVdevCount} VDEV(s) as {topoShort} ({actFrac * 100f:F0}%{rateStr} · fenced until 100%).";
                        }
                        else if (bucket.MovingZvolCount > 0)
                        {
                            actFrac = Mathf.Clamp01(bucket.MovingProgressSum / bucket.MovingZvolCount);
                            string dstPart = !string.IsNullOrEmpty(bucket.DrainingToPoolDisplay) ? $" -> {bucket.DrainingToPoolDisplay}" : string.Empty;
                            string rateStr = bucket.MovingRateSum > 0.01f ? $" · {bucket.MovingRateSum:F1} GB/s" : string.Empty;
                            actLeft = !string.IsNullOrEmpty(bucket.DrainingToPoolDisplay)
                                ? $"DRAIN -> {bucket.DrainingToPoolDisplay}"
                                : "LIVE ZFS TRANSFER";
                            actRight = $"{actFrac * 100f:F0}%{rateStr}";
                            actCol = MsrImGuiStyle.AccentCyan;
                            actLeftCol = MsrImGuiStyle.AccentCyan;
                            actRightCol = MsrImGuiStyle.TextPrimary;
                            actTip = $"Live OpenZFS send/recv streaming {bucket.MovingZvolCount} ZVOL dataset(s){dstPart} ({actFrac * 100f:F0}%{rateStr} · 0 ms VM lag).";
                        }
                        else if (bucket.DrainingVdevCount > 0)
                        {
                            actFrac = Mathf.Clamp01(bucket.DrainingProgressSum / bucket.DrainingVdevCount);
                            bool isPoolMove = !string.IsNullOrEmpty(bucket.PendingPoolMoveDisplay);
                            actLeft = isPoolMove ? $"MOVE -> {bucket.PendingPoolMoveDisplay}" : $"VDEV DRAIN ({bucket.DrainingVdevCount})";
                            actRight = isPoolMove ? $"{actFrac * 100f:F0}% · draining" : $"{actFrac * 100f:F0}% · maint";
                            actCol = MsrImGuiStyle.AccentCyan;
                            actLeftCol = MsrImGuiStyle.AccentCyan;
                            actRightCol = MsrImGuiStyle.TextPrimary;
                            actTip = isPoolMove
                                ? $"Drain & Move: evacuating {bucket.DrainingVdevCount} VDEV shelf(s) into '{bucket.DisplayName}', then auto-moving to '{bucket.PendingPoolMoveDisplay}' ({actFrac * 100f:F0}%)."
                                : $"Evacuating {bucket.DrainingVdevCount} VDEV shelf(s) onto sibling VDEVs in '{bucket.DisplayName}' before entering Maintenance Mode ({actFrac * 100f:F0}%).";
                        }
                        else if (bucket.ResilverVdevCount > 0)
                        {
                            actFrac = Mathf.Clamp01(bucket.ResilverProgressSum / bucket.ResilverVdevCount);
                            string rateStr = bucket.ResilverRateSum > 0.01f ? $" · {bucket.ResilverRateSum:F1} GB/s" : string.Empty;
                            actLeft = $"ZFS RESILVER ({bucket.ResilverVdevCount})";
                            actRight = $"{actFrac * 100f:F0}%{rateStr}";
                            actCol = MsrImGuiStyle.AccentCyan;
                            actLeftCol = MsrImGuiStyle.AccentCyan;
                            actRightCol = MsrImGuiStyle.TextPrimary;
                            actTip = $"Rebuilding live ZFS blocks on {bucket.ResilverVdevCount} VDEV shelf(s) ({actFrac * 100f:F0}%{rateStr}).";
                        }
                        else
                        {
                            actFrac = 0f;
                            actLeft = "ZFS ACTIVITY";
                            actRight = "Idle · 0 tasks";
                            actCol = MsrImGuiStyle.TextMuted;
                            actLeftCol = MsrImGuiStyle.TextMuted;
                            actRightCol = MsrImGuiStyle.TextMuted;
                            actTip = "No active OpenZFS initialization, resilver, VDEV drain, or ZVOL transfer in this zpool.";
                        }

                        DrawPoolHeaderGauge(
                            $"##zp_act_{poolIdx}",
                            new Vector2(rowOrigin.x + capBarW + gapW + ioBarW + gapW, rowOrigin.y),
                            actBarW,
                            actLeft,
                            actRight,
                            actFrac,
                            0f,
                            0f,
                            actCol,
                            overReserved: false,
                            projDrainFrac: -1f,
                            projOverflow: false,
                            actTip,
                            leftLabelCol: actLeftCol,
                            rightTextCol: actRightCol);

                        float gaugeH = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 11f);
                        ImGui.SetCursorScreenPos(rowOrigin);
                        ImGui.Dummy(new Vector2(fullBarRowW, gaugeH));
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

        private long DrawPoolVdevChiclets(PoolBucket bucket)
        {
            long clickedRefId = 0L;
            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            Vector2 start = ImGui.GetCursorScreenPos();
            int count = Math.Min(24, bucket.AllPoolMembers.Count);
            const float chipW = 10f;
            const float chipH = 15f;
            const float gap = 3f;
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
                        $"VDEV '{u.DisplayName}' ({stWord}) · {MsrStorageArrayMath.FormatRaidGeometryShort(u.ArrayMode, memCnt)} · {u.ArrayLiveUsedTb:F1}/{effU:F0} TB ({fill * 100f:F0}%) · {u.ArrayLiveIoGbps:F1} GB/s — Click to inspect 8-bay shelf.",
                        MsrHintTone.Info,
                        "VDEV");
                }
                if (ImGui.IsItemClicked(ImGuiMouseButton.Left))
                    clickedRefId = u.ReferenceId;
            }

            float totalW = count * chipW + Math.Max(0, count - 1) * gap;
            ImGui.SetCursorScreenPos(start);
            ImGui.Dummy(new Vector2(totalW, MsrImGuiWidgets.FrameHeight));
            return clickedRefId;
        }

        private static void DrawPoolHeaderGauge(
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
            string tooltip,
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
            if (ImGui.IsItemHovered() && !string.IsNullOrEmpty(tooltip))
                MsrImGuiWidgets.SetHoverHint(tooltip, MsrHintTone.Metric, "ZFS");
            ImGui.SetCursorScreenPos(prev);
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
            for (int i = 0; i < bucket.AllPoolMembers.Count; i++)
            {
                MsrGroupMemberSnapshot m = bucket.AllPoolMembers[i];
                MsrUnitSnapshot u = m.Unit;
                if (u.IsDraining || u.IsInMaintenance) continue;
                if (m.Rack != null && (!m.Rack.IsOnline || m.Rack.IsHalted)) continue;
                if (u.ArrayHealth == MsrArrayHealth.Offline) continue;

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

                if (wouldDrain)
                {
                    float effUsable = u.ArrayUsableTb > 0.01f ? u.ArrayUsableTb : u.Specs.StorageTb;
                    remainingActiveUsableTb = Mathf.Max(0f, remainingActiveUsableTb - effUsable);
                    anyTargetInThisPool = true;
                }
            }
        }

        private float EstimatePoolFormatSeconds(PoolBucket bucket, MsrRaidMode targetMode)
        {
            float worstSec = 0f;
            for (int i = 0; i < bucket.AllPoolMembers.Count; i++)
            {
                MsrUnitSnapshot u = bucket.AllPoolMembers[i].Unit;
                int healthy = CountHealthyBaysFromSnapshot(u);
                if (healthy <= 0) continue;
                float rawTb = 0f;
                float sumIo = 0f;
                float minIo = float.MaxValue;
                for (int b = 0; b < 8; b++)
                {
                    if (!_bayOccScratch[b] || !_bayHealthyScratch[b]) continue;
                    rawTb += MsrStorageArrayMath.GetDriveCapacityTb(_bayTierScratch[b]);
                    float io = MsrStorageArrayMath.GetDriveThroughputGbps(_bayTierScratch[b]);
                    sumIo += io;
                    if (io < minIo) minIo = io;
                }
                if (rawTb <= 0.01f || sumIo <= 0.01f) continue;
                if (minIo == float.MaxValue) minIo = 1.0f;
                MsrRaidMode effMode = MsrStorageTopologyMath.ResolveBestAchievableVdevMode(targetMode, healthy);
                float fmtGb = MsrStorageArrayMath.ComputeVdevFormatTotalGb(rawTb, effMode);
                float rate = Math.Max(0.25f, Math.Min(minIo, Math.Max(minIo * 0.50f, sumIo * 0.50f)));
                float sec = fmtGb / rate;
                if (sec > worstSec) worstSec = sec;
            }
            return worstSec;
        }

        private float EstimateProjectedPoolUsableTb(PoolBucket bucket, MsrRaidMode targetMode)
        {
            float sumProj = 0f;
            for (int i = 0; i < bucket.AllPoolMembers.Count; i++)
            {
                MsrUnitSnapshot u = bucket.AllPoolMembers[i].Unit;
                int healthy = CountHealthyBaysFromSnapshot(u);
                if (healthy <= 0) continue;
                MsrRaidMode effMode = MsrStorageTopologyMath.ResolveBestAchievableVdevMode(targetMode, healthy);
                if (MsrStorageTopologyMath.TryPreviewSetArrayMode(
                        u.ArrayMode, effMode, u.ArraySpareBayIndex,
                        0f, 0f, 0, 1.0f,
                        _bayTierScratch, _bayOccScratch, _bayHealthyScratch,
                        out _, out float projTb, out _, allowPoolOnlineReshape: true))
                {
                    sumProj += projTb;
                }
                else
                {
                    sumProj += u.ArrayUsableTb > 0.01f ? u.ArrayUsableTb : u.Specs.StorageTb;
                }
            }
            return sumProj;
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
            float colStripeW = Mathf.Ceil(Mathf.Max(ImGui.CalcTextSize("Distribution").x, ImGui.CalcTextSize("18 VDEVs").x) + 18f);
            float colStW = MsrKit.MeasureCellStatus("NEEDS RESYNC") + 8f;
            float colActW = hasOtherPools
                ? Mathf.Ceil(Mathf.Max(MsrImGuiWidgets.MeasureButtonWidth("Resync from WAN"), 168f) + 12f)
                : Mathf.Ceil(MsrImGuiWidgets.MeasureButtonWidth("Resync from WAN") + 12f);

            _zvolCols[0] = MsrTableColumn.Stretch($"ZVOL Datasets in '{bucket.DisplayName}' ({bucket.Zvols.Count})", 1.40f);
            _zvolCols[1] = MsrTableColumn.Stretch("Written / ZVOL Quota", 1.05f);
            _zvolCols[2] = MsrTableColumn.Fixed("Distribution", colStripeW);
            _zvolCols[3] = MsrTableColumn.Status(colStW);
            _zvolCols[4] = MsrTableColumn.Actions(colActW, hasOtherPools ? "Pool Assignment" : "Actions");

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
                    ? $" ({zv.ShareInThisPool * 100f:F0}% in this zpool)"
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
                             : zv.IsMoving ? MsrImGuiStyle.AccentCyan
                             : MsrImGuiStyle.UnitStorage;
                DrawCellDualKneeMeter(
                    qFrac,
                    1.0f,
                    0f,
                    $"{MsrHardwareSpecs.FormatStorageTb(zv.WrittenTb)} / {MsrHardwareSpecs.FormatStorageTb(zv.QuotaTb)}",
                    zCol,
                    overReserved: false,
                    $"Live ZVOL written: {MsrHardwareSpecs.FormatStorageTb(zv.WrittenTb)} of {MsrHardwareSpecs.FormatStorageTb(zv.QuotaTb)} provisioned ZVOL quota.");

                // Col 2: Dynamic stripe VDEV count
                MsrKit.CellMuted($"{zv.StripedVdevCount} VDEV{(zv.StripedVdevCount == 1 ? "" : "s")}");

                // Col 3: Status
                if (zv.NeedsResync)
                    MsrKit.CellStatusCol("NEEDS RESYNC", MsrImGuiStyle.StatusErr, "VDEV lost redundancy — replace failed SSDs and click 'Resync from WAN'.");
                else if (zv.IsMoving)
                {
                    string mvLabel = !string.IsNullOrEmpty(zv.MovingToPoolDisplay)
                        ? $"-> {zv.MovingToPoolDisplay} {zv.MoveProgress01 * 100f:F0}%"
                        : $"MOVING {zv.MoveProgress01 * 100f:F0}%";
                    string mvHint = !string.IsNullOrEmpty(zv.MovingToPoolDisplay)
                        ? $"Live ZFS send/recv into '{zv.MovingToPoolDisplay}' at {zv.MoveRateGBps:F2} GB/s (0 ms VM lag)."
                        : (zv.MoveRateGBps > 0.01f ? $"ZFS dataset migration/rebalance streaming at {zv.MoveRateGBps:F2} GB/s." : "ZFS block rebalance queued...");
                    MsrKit.CellStatusCol(mvLabel, MsrImGuiStyle.AccentCyan, mvHint);
                }
                else if (zv.IsQuiesced)
                    MsrKit.CellStatusCol("QUIESCED", MsrImGuiStyle.StatusWarn, "Cleanly paused while VDEV shelf is in Maintenance Mode (0 SLA crash penalty).");
                else
                    MsrKit.CellStatusCol("ONLINE", MsrImGuiStyle.StatusOk);

                // Col 4: Resync or Move ZVOL to another zpool
                ImGui.TableNextColumn();
                if (zv.NeedsResync && !zv.IsRdDataset)
                {
                    if (ctx.ViewOnly) ImGui.BeginDisabled(true);
                    if (MsrImGuiWidgets.Button("Resync from WAN##ZvResync", MsrImGuiStyle.ToneOrange) && !ctx.ViewOnly)
                    {
                        if (!ctx.GuardPreviewMutation("Resync from WAN"))
                        {
                            if (ctx.Motherboard != null && !MsrUiRuntime.IsPreviewMode)
                                ctx.Motherboard.SendResyncFailedVolume(zv.ContractId);
                            else
                                MsrHypervisorEngine.ResyncFailedVolume(zv.ContractId, out _);
                            feedback.Show($"Started 35% WAN ZVOL resync for '{zv.Label}'.", 4.5f, MsrImGuiStyle.AccentCyan);
                            ctx.RequestRefresh();
                        }
                    }
                    if (ctx.ViewOnly) ImGui.EndDisabled();
                }
                else if (!zv.IsMoving && hasOtherPools && !ctx.ViewOnly)
                {
                    MsrStoragePoolOp moveOp = zv.IsRdDataset ? MsrStoragePoolOp.SetRdPool : MsrStoragePoolOp.SetContractPool;
                    ImGui.SetNextItemWidth(-1f);
                    if (ImGui.BeginCombo("##MoveZvolPool", "Move ZVOL..."))
                    {
                        bool isAuto = string.IsNullOrEmpty(zv.PreferredPool);
                        if (ImGui.Selectable("Auto zpool (Best Headroom)##zvp_auto", isAuto) && !isAuto)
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
                        if (!inDefNow && ImGui.Selectable($"Move -> {MsrStorageArrayMath.DefaultPoolLabel}##zvp_def", false))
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
                            if (ImGui.Selectable($"Move -> {cPool}##zvp_c_{pi}", false))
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
                string summary = $"{rst}  ·  {bucket.Members.Count} VDEV{(bucket.Members.Count == 1 ? "" : "s")} ({rackSsdCount} SSDs)  ·  {MsrHardwareSpecs.FormatStorageTb(bucket.LiveTb)}/{MsrHardwareSpecs.FormatStorageTb(bucket.UsableTb)}  ·  Res {MsrHardwareSpecs.FormatStorageTb(bucket.ReservedTb)}  ·  {rack.ChassisTempC:F0}°C";
                int swatch = MsrPaintColors.IsCustomPainted(rack.PaintColorIndex) ? rack.PaintColorIndex : -1;

                float hdrW = Mathf.Max(160f, ImGui.GetContentRegionAvail().x - rightW - sp);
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
                    if (ctx.ControlButton(prLbl, allInRackPool ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneOk, minWidth: poolRackW, fixedHeight: hdrH) && !disablePoolRack)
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
                            ? $"Draining & moving {_batchRefIdScratch.Count} VDEV Shelf(s) on '{rack.DisplayName}' into ZFS Pool '{rackPoolName}'."
                            : $"Moved {_batchRefIdScratch.Count} empty VDEV Shelf(s) on '{rack.DisplayName}' into ZFS Pool '{rackPoolName}'.";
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
                                ? $"All {bucket.Members.Count} VDEV Shelf(s) in '{rack.DisplayName}' are enrolled in ZFS Pool '{rackPoolName}'."
                                : $"Locked: {rackBlockedByData} VDEV Shelf(s) on '{rack.DisplayName}' hold data with no sibling headroom in their current zpool — Drain the zpool first.";
                            MsrImGuiWidgets.SetHoverHint(prDisTip, allInRackPool ? MsrHintTone.Info : MsrHintTone.Warn, "RACK ZPOOL");
                        }
                    }
                    else if (ImGui.IsItemHovered())
                    {
                        string prTip = rackDrainToMove > 0
                            ? $"Combine {rackMovable} VDEV Shelf(s) on '{rack.DisplayName}' into '{rackPoolName}' ({rackEmptyToMove} instant, {rackDrainToMove} Drain & Move)."
                            : $"Combine {rackEmptyToMove} empty 2U VDEV Shelf(s) ({rackSsdCount} SSDs · {MsrHardwareSpecs.FormatStorageTb(bucket.UsableTb)}) in '{rack.DisplayName}' into dedicated ZFS Pool '{rackPoolName}'.";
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
            float smartW = Mathf.Max(58f, ImGui.CalcTextSize("100% MV").x + 8f);
            float waitW = Mathf.Max(44f, ImGui.CalcTextSize("+99 ms").x + 4f);
            float actW = MsrKit.MeasureRowActionsWidth("Bays", "Resume", "...") + 10f;

            int colCount = showSelectCol ? 9 : 8;
            float fixedTotal = (showSelectCol ? chkW : 0f) + stW + smartW + waitW + actW + ImGui.GetStyle().CellPadding.x * 2f * colCount;
            bool compact = ImGui.GetContentRegionAvail().x - fixedTotal < 440f;
            if (compact)
                actW = MsrKit.MeasureRowActionsMenuWidth("Actions") + 8f;

            int ci = 0;
            if (showSelectCol)
                _serverCols[ci++] = MsrTableColumn.Fixed("Sel", chkW, ImGuiTableColumnFlags.NoSort);
            _serverCols[ci++] = MsrTableColumn.Status(stW);
            _serverCols[ci++] = MsrTableColumn.Stretch("2U VDEV Shelf", compact ? 1.05f : 0.96f);
            _serverCols[ci++] = MsrTableColumn.Stretch(compact ? "VDEV" : "VDEV Layout", compact ? 1.12f : 1.42f);
            _serverCols[ci++] = MsrTableColumn.Stretch("Written / Usable", compact ? 1.02f : 1.10f);
            _serverCols[ci++] = MsrTableColumn.Stretch("VDEV I/O", compact ? 0.96f : 1.12f);
            _serverCols[ci++] = MsrTableColumn.Fixed("SMART", smartW);
            _serverCols[ci++] = MsrTableColumn.Fixed("Wait", waitW);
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
                        MsrImGuiWidgets.SetHoverHint($"Select VDEV Shelf '{u.DisplayName}' for batch Hot Spare / Maintenance / zpool actions.", MsrHintTone.Info, "SELECT");
                }

                // Col 1: Status
                (string stTxt, Vector4 stCol, string stHint) = ResolveArrayRowStatus(m.Rack, u);
                MsrKit.CellStatusCol(stTxt, stCol, stHint);

                // Col 2: VDEV Shelf Name + Rack/U/Temp
                ImGui.TableNextColumn();
                if (MsrPaintColors.IsCustomPainted(u.PaintColorIndex))
                {
                    MsrPaintColors.DrawInlinePaintChipOnly(u.PaintColorIndex, "Shelf Paint");
                    ImGui.SameLine(0f, 5f);
                }
                MsrKit.CellAlignText();
                float srvCellW = ImGui.GetContentRegionAvail().x;
                float nameW = ImGui.CalcTextSize(u.DisplayName).x;
                bool hot = m.Rack != null && m.Rack.ChassisTempC >= 45f;
                string uRange = MsrConsoleFormatters.FormatUnitURange(u, "-");
                string poolPrefix = (showPoolTag && !MsrStorageArrayMath.IsDefaultPoolName(u.ArrayPoolName))
                    ? $"[{u.ArrayPoolName}] "
                    : string.Empty;
                string srvWhere = m.Rack == null
                    ? $"{poolPrefix}{uRange}"
                    : (hideRackInLabel ? $"{poolPrefix}{uRange}" : $"{poolPrefix}{m.Rack.DisplayName} {uRange} · {m.Rack.ChassisTempC:F0}°C");
                bool whereFits = nameW + 8f + ImGui.CalcTextSize(srvWhere).x <= srvCellW;
                Vector4 nameCol = isSel ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.UnitStorage;

                if (MsrKit.LinkText(u.DisplayName, nameCol, Mathf.Min(nameW, srvCellW)))
                {
                    if (isSel) _selectedStorageRefId = 0L;
                    else { _selectedStorageRefId = u.ReferenceId; _scrollToDrawerPending = true; }
                }
                if (ImGui.IsItemHovered())
                {
                    string locPrefix = whereFits || m.Rack == null ? string.Empty : $"{m.Rack.DisplayName} {uRange} · {m.Rack.ChassisTempC:F0}°C · ";
                    MsrImGuiWidgets.SetHoverHint(
                        isSel
                            ? $"{locPrefix}Click to close the 8-bay NVMe VDEV schematic"
                            : $"{locPrefix}Click to inspect the 8 front NVMe bays, Hot Spare, and SMART wear",
                        MsrHintTone.Info, "VDEV");
                }
                if (whereFits)
                {
                    ImGui.SameLine(0f, 8f);
                    MsrImGuiWidgets.TextColored(!hideRackInLabel && hot ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextMuted, srvWhere);
                }

                // Col 3: VDEV Geometry + Spare / Evicted / Under-width tags
                ImGui.TableNextColumn();
                MsrKit.CellAlignText();
                int memCnt = u.ArrayMemberCount > 0 ? u.ArrayMemberCount : u.HealthySsdCount;
                string geomFull = u.SsdCount == 0
                    ? "Empty (0/8)"
                    : MsrStorageArrayMath.FormatRaidGeometryShort(u.ArrayMode, memCnt);
                string geomShort = u.SsdCount == 0 ? "0/8 SSD"
                                 : u.ArrayMode == MsrRaidMode.Raid5 ? $"RZ1 {Math.Max(0, memCnt - 1)}D+1P"
                                 : u.ArrayMode == MsrRaidMode.Raid6 ? $"RZ2 {Math.Max(0, memCnt - 2)}D+2P"
                                 : u.ArrayMode == MsrRaidMode.Raid10 ? $"MIR {memCnt / 2}x2M"
                                 : $"STR {memCnt}D";

                string spChip = u.ArraySpareBayIndex >= 0 ? "+SP" : null;
                string evChip = u.ArrayEvictedFailedBayMask != 0 ? "!EV" : null;
                float chipsW = 0f;
                if (spChip != null) chipsW += MsrKit.MeasureTag(spChip) + 4f;
                if (evChip != null) chipsW += MsrKit.MeasureTag(evChip) + 4f;

                float geomBudget = Mathf.Max(28f, ImGui.GetContentRegionAvail().x - chipsW);
                string geomShown = (!compact && ImGui.CalcTextSize(geomFull).x <= geomBudget) ? geomFull : geomShort;
                Vector4 geomCol = u.SsdCount == 0 ? MsrImGuiStyle.TextMuted
                                : u.ArrayMode == MsrRaidMode.Jbod ? MsrImGuiStyle.StatusWarn
                                : MsrImGuiStyle.TextPrimary;
                MsrImGuiWidgets.TextEllipsis(geomCol, geomShown, geomBudget);
                if (ImGui.IsItemHovered())
                {
                    int tol = MsrStorageArrayMath.GetFaultTolerance(u.ArrayMode);
                    MsrImGuiWidgets.SetHoverHint(
                        $"{geomFull} · {u.HealthySsdCount}/{u.SsdCount} healthy SSDs · {tol}-SSD fault tolerance · {MsrStorageArrayMath.GetWriteAmplification(u.ArrayMode):F2}x CoW write amp",
                        MsrHintTone.Info, "VDEV");
                }
                if (spChip != null)
                {
                    ImGui.SameLine(0f, 4f);
                    MsrKit.Tag(spChip, MsrImGuiStyle.StatusOk, $"Standby Hot Spare in Bay {u.ArraySpareBayIndex + 1} (0 wear, auto-promotes on SSD failure).");
                }
                if (evChip != null)
                {
                    ImGui.SameLine(0f, 4f);
                    MsrKit.Tag(evChip, MsrImGuiStyle.StatusErr, "Evicted 0% SMART SSD seated — pull dead drive & insert replacement to re-arm spare.");
                }

                // Col 4: Dual-Layer Written / Usable visual meter + 80% ZFS CoW tick mark (or cyan INIT formatting meter!)
                bool isFmtInit = u.ArrayRebuildingBayIndex == MsrStorageArrayState.VdevFormatInitIndex;
                float effUsable = u.ArrayUsableTb > 0.01f || u.ArrayHealth == MsrArrayHealth.Offline || isFmtInit ? u.ArrayUsableTb : u.Specs.StorageTb;
                if (isFmtInit)
                {
                    ImGui.TableNextColumn();
                    MsrKit.CellAlignToFrame(MsrKit.CellMeterHeight);
                    DrawCellDualKneeMeter(
                        u.ArrayRebuildProgress01,
                        0f,
                        0f,
                        $"INIT {u.ArrayRebuildProgress01 * 100f:F0}%",
                        MsrImGuiStyle.AccentCyan,
                        overReserved: false,
                        $"Initializing / formatting {geomFull} ({u.ArrayRebuildProgress01 * 100f:F0}% · {u.ArrayRebuildRateGBps:F1} GB/s). Fenced until 100%.");
                }
                else if (effUsable > 0.01f)
                {
                    float capFrac = u.ArrayLiveUsedTb / effUsable;
                    float resFrac = u.ArrayAllocatedTb / effUsable;
                    bool overRes = u.ArrayAllocatedTb > effUsable * effThin + 0.1f;
                    Vector4 capFillCol = (u.ArrayIsSanFull || capFrac >= MsrStorageArrayMath.ZfsCowWarnCeilingFrac) ? MsrImGuiStyle.StatusErr
                                       : (u.ArrayIsSanHigh || capFrac >= MsrStorageArrayMath.ZfsCowOptimalCeilingFrac || overRes) ? MsrImGuiStyle.StatusWarn
                                       : MsrImGuiStyle.AccentCyan;

                    ImGui.TableNextColumn();
                    MsrKit.CellAlignToFrame(MsrKit.CellMeterHeight);
                    float capCellW = ImGui.GetContentRegionAvail().x;
                    string capFull = $"{u.ArrayLiveUsedTb:F1} / {effUsable:F0} TB";
                    string capShort = $"{u.ArrayLiveUsedTb:F1}/{effUsable:F0}T";
                    string capTxt = (!compact && ImGui.CalcTextSize(capFull).x <= capCellW) ? capFull : capShort;
                    string capHint =
                        $"Written on VDEV: {MsrHardwareSpecs.FormatStorageTb(u.ArrayLiveUsedTb)} / {MsrHardwareSpecs.FormatStorageTb(effUsable)} ({capFrac * 100f:F0}% — 80% CoW tick)\n" +
                        $"Reserved ZVOL Quota: {MsrHardwareSpecs.FormatStorageTb(u.ArrayAllocatedTb)} / {MsrHardwareSpecs.FormatStorageTb(effUsable * effThin)}";
                    DrawCellDualKneeMeter(capFrac, resFrac, MsrStorageArrayMath.ZfsCowOptimalCeilingFrac, capTxt, capFillCol, overRes, capHint);
                }
                else
                {
                    MsrKit.CellMuted(u.ArrayHealth == MsrArrayHealth.Offline ? "FAULTED" : "0 TB");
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
                    string ioTxt = (!compact && ImGui.CalcTextSize(ioFull).x <= ioCellW) ? ioFull : ioShort;
                    string ioHint = $"Live VDEV throughput: {u.ArrayLiveIoGbps:F2} / {effIo:F2} GB/s ({ioFrac * 100f:F0}% — 75% zero-lag knee)";
                    DrawCellDualKneeMeter(ioFrac, 0f, 0.75f, ioTxt, ioFillCol, overReserved: false, ioHint);
                }
                else
                {
                    MsrKit.CellMuted("0 GB/s");
                }

                // Col 6: Worst SSD SMART % + Moving badge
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
                    MsrImGuiWidgets.TextColored(smCol, $"{u.WorstDriveHealthPct}%");
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint($"Worst NVMe SSD SMART health across {u.SsdCount} drive(s): {u.WorstDriveHealthPct}%.", MsrHintTone.Info, "SMART");
                    if (u.ArrayHasMovingVolume)
                    {
                        ImGui.SameLine(0f, 4f);
                        MsrKit.Tag("MV", MsrImGuiStyle.AccentCyan, "OpenZFS dynamic block evacuation / stripe rebalance active.");
                    }
                }

                // Col 7: Wait (ms)
                float arrWait = u.ArraySanIoDelayMs;
                Vector4 waitCol = arrWait > 15f ? MsrImGuiStyle.StatusErr
                                : arrWait > 2f ? MsrImGuiStyle.StatusWarn
                                : MsrImGuiStyle.TextSecondary;
                MsrKit.CellText(arrWait > 0.1f ? $"+{arrWait:F0} ms" : "0 ms", waitCol,
                    arrWait > 0.1f ? $"VDEV CoW / I/O wait +{arrWait:F1} ms (triggered above 80% written fill or 75% I/O)." : "0 ms — optimal ZFS CoW & queue headroom.");

                // Col 8: Actions ('Bays'/'Close', 'Drain'/'Cancel'/'Resume', '...')
                MsrRack12U srvAnchor = m.Rack?.RackRef ?? anchorRack;
                bool inMaint = u.IsDraining || u.IsInMaintenance;
                string maintLbl = u.IsDraining ? "Cancel" : (u.IsInMaintenance ? "Resume" : "Drain");
                bool hasLuns = u.ArrayAllocatedTb > 0.01f || u.ArrayHostedVolumeCount > 0 ||
                               MsrHypervisorEngine.HasStorageAllocatedVolumes(u.ReferenceId);
                bool hasEligibleEvacSibling = false;
                string rowPoolKey = MsrStorageArrayMath.SanitizePoolName(u.ArrayPoolName);
                string rowPoolDisp = MsrStorageArrayMath.FormatPoolDisplayName(rowPoolKey);
                if (hasLuns && !ctx.ViewOnly && !u.IsDraining && !u.ArrayHasMovingVolume)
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

                _rowActions[0] = MsrAction.Ghost(
                    "##scfg",
                    isSel ? "Close" : "Bays",
                    MsrTone.Brand,
                    hint: isSel ? "Close the 8-bay NVMe VDEV schematic." : $"Inspect 8 front NVMe bays, Hot Spare, and SMART wear on '{u.DisplayName}'.",
                    hintTag: "VDEV",
                    active: isSel);
                _rowActions[1] = MsrAction.Ghost(
                    "##smaint",
                    maintLbl,
                    inMaint ? MsrTone.Ok : MsrTone.Warn,
                    hint: u.IsDraining
                        ? "Cancel VDEV evacuation and keep shelf active."
                        : (u.IsInMaintenance
                            ? "Exit Maintenance Mode and return this VDEV shelf to active zpool striping."
                            : $"Evacuate blocks to sibling VDEVs in '{rowPoolDisp}' & enter Maintenance Mode (hover to preview zpool fill impact!)."),
                    hintTag: "MAINT",
                    disabled: ctx.ViewOnly,
                    active: inMaint);
                _rowActions[2] = MsrAction.Ghost(
                    "##sevac",
                    "Evacuate VDEV",
                    MsrTone.Info,
                    hint: canEvacLive
                        ? $"Drain all ZVOL blocks off '{u.DisplayName}' onto sibling VDEVs in '{rowPoolDisp}'."
                        : $"Requires hosted ZVOL blocks and at least 1 other active online VDEV shelf in '{rowPoolDisp}' (or use 'Drain...' on the zpool).",
                    hintTag: "EVACUATE",
                    disabled: !canEvacLive);
                _rowActions[3] = MsrAction.Ghost(
                    "##shw",
                    "Hardware tab",
                    MsrTone.Info,
                    hint: $"Open '{u.DisplayName}' in the Hardware Rack Inspector.",
                    hintTag: "HARDWARE");
                _rowActions[4] = MsrAction.Ghost(
                    "##sloc",
                    locating ? "Stop locating" : "Locate in 3D",
                    MsrTone.Brand,
                    hint: locating ? "Stop 3D UID Locator Beacon." : "Blink 3D UID Locator Beacon on this VDEV Shelf.",
                    hintTag: "LOCATE",
                    active: locating);
                _rowActions[5] = MsrAction.Danger(
                    "##srem",
                    "Remove from cluster",
                    hint: hasLuns
                        ? "Locked: VDEV still holds ZVOL blocks — click 'Drain' or 'Evacuate VDEV' first."
                        : $"Remove '{u.DisplayName}' from '{grp.GroupName}' (back to unassigned hardware).",
                    hintTag: hasLuns ? "LOCKED" : "UNASSIGN",
                    disabled: ctx.ViewOnly || hasLuns,
                    separatorBefore: true,
                    hintTone: hasLuns ? MsrHintTone.Warn : MsrHintTone.Info);

                ImGui.TableNextColumn();
                Vector2 actCellMin = ImGui.GetCursorScreenPos();
                MsrKit.CellAlignToFrame(MsrKit.PillHeight);
                int act = MsrKit.RowActions(
                    "##sact",
                    _rowActions,
                    6,
                    maxInline: compact ? 0 : 2,
                    foldToMenu: compact,
                    overflowLabel: compact ? "Actions" : "...",
                    overflowHint: $"More actions for '{u.DisplayName}' (Evacuate VDEV, Hardware, Locate, Remove).");

                // Detect hover over inline 'Drain' ghost button (respecting window hover & clip rect so popups/scroll never false-trigger)
                if (!compact && !inMaint && !ctx.ViewOnly && ImGui.IsWindowHovered())
                {
                    float baysW = MsrKit.MeasureRowAction(isSel ? "Close" : "Bays");
                    float drnW = MsrKit.MeasureRowAction("Drain");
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
                                    ? (u.IsDraining ? $"Cancelled VDEV drain on '{u.DisplayName}'." : $"Exited Maintenance Mode on '{u.DisplayName}'.")
                                    : $"Draining VDEV '{u.DisplayName}' into Maintenance Mode.",
                                3.8f,
                                inMaint ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.AccentCyan);
                            ctx.RequestRefresh();
                        }
                        break;

                    case 2:
                        if (!ctx.GuardPreviewMutation($"Evacuate {u.DisplayName}"))
                        {
                            if (ctx.Motherboard != null && !MsrUiRuntime.IsPreviewMode)
                                ctx.Motherboard.SendMoveStorageVolume(u.ReferenceId, -1, 0L, -1);
                            else
                                MsrHypervisorEngine.MoveStorageVolume(u.ReferenceId, -1, 0L, -1, out _);
                            feedback.Show($"Evacuating ZVOL blocks off '{u.DisplayName}' across active zpool VDEVs.", 4.5f, MsrImGuiStyle.AccentCyan);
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

        private static void DrawCellDualKneeMeter(
            float liveFrac,
            float resFrac,
            float kneeFrac,
            string text,
            Vector4 fillCol,
            bool overReserved,
            string hint)
        {
            float w = Mathf.Max(24f, ImGui.GetContentRegionAvail().x);
            Vector2 p = ImGui.GetCursorScreenPos();
            float lh = MsrImGuiWidgets.LineHeight;
            ImDrawListPtr dl = ImGui.GetWindowDrawList();

            string shown = MsrImGuiWidgets.TruncateToWidth(text ?? string.Empty, w);
            dl.AddText(p, MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), shown);
            DrawZfsDualKneeTrack(dl, new Vector2(p.x, p.y + lh + 2f), w, 4f, liveFrac, resFrac, kneeFrac, fillCol, overReserved);
            ImGui.Dummy(new Vector2(w, MsrKit.CellMeterHeight));

            if (ImGui.IsItemHovered() && !string.IsNullOrEmpty(hint))
                MsrImGuiWidgets.SetHoverHint(hint, MsrHintTone.Metric, "ZFS");
        }

        // =====================================================================
        // 8-BAY PHYSICAL NVMe VDEV SHELF DRAWER
        // =====================================================================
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
                    string locStr = rk != null ? $" · {rk.DisplayName} {MsrConsoleFormatters.FormatUnitURange(u, "-")}" : string.Empty;
                    string title = $"VDEV {u.DisplayName} — {MsrStorageArrayMath.FormatRaidGeometryShort(u.ArrayMode, memCnt)}{locStr}";
                    MsrKit.EntityTitle(title, stTxt, stCol, Math.Min(220f, availW * 0.36f));

                    bool hasLuns = u.ArrayLiveUsedTb > 0.01f || u.ArrayAllocatedTb > 0.01f || u.ArrayHostedVolumeCount > 0;
                    bool inMaint = u.IsDraining || u.IsInMaintenance;
                    bool canEvacAll = !ctx.ViewOnly && !u.IsDraining && !u.ArrayHasMovingVolume &&
                                      hasLuns && _healthySiblings.Count > 0 && sumSiblingsFreePhys >= u.ArrayLiveUsedTb - 0.05f;
                    string maintBtnLbl = u.IsDraining
                        ? (u.ArrayHasPendingPoolMove ? "Cancel Move" : "Cancel Drain")
                        : (u.IsInMaintenance ? "Exit Maint" : "Drain / Maint");
                    string idxTxt = navList.Count > 1 && navIdx >= 0 ? $"{navIdx + 1}/{navList.Count}" : null;

                    float stepW = navList.Count > 1
                        ? (MsrImGuiWidgets.MeasureButtonWidth("<") + MsrImGuiWidgets.MeasureButtonWidth(">") + (idxTxt != null ? ImGui.CalcTextSize(idxTxt).x + 12f : 4f) + 8f)
                        : 0f;
                    float evacW = MsrImGuiWidgets.MeasureButtonWidth("Evacuate VDEV");
                    float maintW = !ctx.ViewOnly ? MsrImGuiWidgets.MeasureButtonWidth(maintBtnLbl) + 6f : 0f;
                    float closeW = MsrImGuiWidgets.MeasureButtonWidth("Close");
                    float totalRightW = stepW + evacW + maintW + closeW + 14f + padR;

                    if (availW > totalRightW + 180f)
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

                    if (!canEvacAll) ImGui.BeginDisabled(true);
                    if (ctx.ControlButton("Evacuate VDEV##DrwEvacAll", MsrImGuiStyle.ToneDark) && canEvacAll)
                    {
                        if (!ctx.GuardPreviewMutation("Evacuate VDEV"))
                        {
                            if (ctx.Motherboard != null && !MsrUiRuntime.IsPreviewMode)
                                ctx.Motherboard.SendMoveStorageVolume(u.ReferenceId, -1, 0L, -1);
                            else
                                MsrHypervisorEngine.MoveStorageVolume(u.ReferenceId, -1, 0L, -1, out _);
                            localFeedback.Show($"Evacuating ZVOL blocks off '{u.DisplayName}' across active zpool VDEVs.", 4.5f, MsrImGuiStyle.AccentCyan);
                            ctx.RequestRefresh();
                        }
                    }
                    if (!canEvacAll)
                    {
                        ImGui.EndDisabled();
                        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled) && hasLuns)
                        {
                            string evacHint = _healthySiblings.Count == 0
                                ? $"Enroll another online 2U VDEV Shelf in '{drwPoolDisp}' to evacuate blocks (or use 'Drain...' on '{drwPoolDisp}' to migrate ZVOLs across pools)."
                                : $"Active sibling VDEV shelves in '{drwPoolDisp}' have {sumSiblingsFreePhys:F1} TB free physical headroom (need {u.ArrayLiveUsedTb:F1} TB).";
                            MsrImGuiWidgets.SetHoverHint(evacHint, MsrHintTone.Warn, "EVACUATE");
                        }
                    }

                    if (!ctx.ViewOnly)
                    {
                        ImGui.SameLine(0f, 6f);
                        if (ctx.ControlButton($"{maintBtnLbl}##DrwMaintBtn", inMaint ? MsrImGuiStyle.ToneOk : MsrImGuiStyle.ToneOrange))
                        {
                            if (!ctx.GuardPreviewMutation($"{maintBtnLbl} on {u.DisplayName}"))
                            {
                                if (ctx.Motherboard != null && !MsrUiRuntime.IsPreviewMode)
                                    ctx.Motherboard.SendSetHostMaintenance(srvAnchor, u.ReferenceId, enter: !inMaint);
                                else
                                    MsrHypervisorEngine.SetHostMaintenance(u.ReferenceId, enter: !inMaint, grp.GroupName, out _);
                                localFeedback.Show(
                                    inMaint
                                        ? $"Exited Maintenance Mode on '{u.DisplayName}'."
                                        : $"Draining VDEV '{u.DisplayName}' into Maintenance Mode.",
                                    4.0f,
                                    inMaint ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.AccentCyan);
                                ctx.RequestRefresh();
                            }
                        }
                        if (!inMaint && ImGui.IsItemHovered())
                            drwDrainHovered = true;
                    }

                    ImGui.SameLine(0f, 6f);
                    if (MsrImGuiWidgets.Button("Close##DrwClose", MsrImGuiStyle.ToneDark))
                        nextSelectedId = 0L;

                    if (u.IsDraining)
                    {
                        ImGui.Spacing();
                        string drnBarTxt = u.ArrayHasPendingPoolMove
                            ? $"DRAIN & MOVE -> '{MsrStorageArrayMath.FormatPoolDisplayName(u.ArrayPendingPoolMoveTarget)}' — Evacuating blocks inside '{drwPoolDisp}' ({u.MaintenanceDrainProgress01 * 100f:F0}%)"
                            : $"ZFS VDEV EVACUATION — Draining blocks across active zpool VDEVs ({u.MaintenanceDrainProgress01 * 100f:F0}%)";
                        MsrImGuiWidgets.UsageBar(u.MaintenanceDrainProgress01, drnBarTxt, MsrImGuiStyle.AccentCyan);
                    }
                    else if (u.IsInMaintenance)
                    {
                        ImGui.Spacing();
                        bool quiesced = u.ArrayHostedVolumeCount > 0 || u.ArrayLiveUsedTb > 0.05f;
                        MsrKit.Callout(
                            "##DrwMaintCallout",
                            quiesced ? MsrTone.Info : MsrTone.Warn,
                            quiesced ? "IN MAINTENANCE (ZVOL BLOCKS QUIESCED)" : "IN MAINTENANCE MODE — SAFE FOR HARDWARE WORK",
                            quiesced
                                ? "ZVOLs touching this VDEV are cleanly paused (0 SLA crash penalty). Click 'Evacuate VDEV' to drain onto active VDEVs, or swap SSDs and click 'Exit Maint'."
                                : "0 ZVOL blocks on this VDEV shelf. Safe to hot-swap SSDs or pull the 2U chassis with a Wrench/Screwdriver.");
                    }

                    if (u.ArrayHealth == MsrArrayHealth.Offline)
                    {
                        ImGui.Spacing();
                        bool canReinit = !ctx.ViewOnly && u.FailedDriveCount == 0 && u.HealthySsdCount > 0;
                        string faultMsg = u.FailedDriveCount > 0
                            ? $"Pull {u.FailedDriveCount} failed (0% SMART) SSD(s) and install healthy replacements to reinitialize this VDEV, then Resync affected ZVOLs from WAN."
                            : u.HealthySsdCount == 0
                                ? "Insert healthy Enterprise SSDs into the front bays to initialize a fresh VDEV, then Resync affected ZVOLs from WAN."
                                : $"Insert missing SSDs to auto-reinitialize at full width, or click 'Reinitialize VDEV' to format the {u.HealthySsdCount} seated healthy SSD(s) now (affected ZVOLs require Resync from WAN).";
                        MsrKit.Callout(
                            "##DrwFaultCallout",
                            MsrTone.Danger,
                            "VDEV FAULTED — EXCEEDED FAULT TOLERANCE",
                            faultMsg);
                        if (canReinit)
                        {
                            ImGui.Spacing();
                            if (ctx.ControlButton($"Reinitialize VDEV ({u.HealthySsdCount} SSDs)##DrwReinitVdev", MsrImGuiStyle.ToneOrange))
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
                                    $"Reinitialized faulted VDEV '{u.DisplayName}' with {u.HealthySsdCount} healthy SSD(s).",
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
                            ? $"ZFS VDEV Initialization (Formatting {MsrStorageArrayMath.FormatRaidGeometryShort(u.ArrayMode, memCnt)})"
                            : u.ArrayRebuildingBayIndex == MsrStorageArrayState.ParityInitRebuildIndex
                                ? "ZFS Online Parity / Mirror Initialization (Live Blocks Only)"
                                : $"ZFS Live-Block Resilver -> Bay {u.ArrayRebuildingBayIndex + 1}";
                        string proTag = !isVdevFmt && u.ArrayIsProactiveRebuild ? " · 1.5x Proactive" : string.Empty;
                        string rateTag = u.ArrayRebuildRateGBps > 0.01f ? $" · {u.ArrayRebuildRateGBps:F2} GB/s" : string.Empty;
                        MsrImGuiWidgets.UsageBar(
                            u.ArrayRebuildProgress01,
                            $"{rebTarget} — {u.ArrayRebuildProgress01 * 100f:F0}%{rateTag}{proTag}",
                            MsrImGuiStyle.AccentCyan);
                    }
                    else if (u.ArraySpareDelaySec > 0.1f)
                    {
                        ImGui.Spacing();
                        MsrImGuiWidgets.Badge($"HOT SPARE AUTO-PROMOTE IN {u.ArraySpareDelaySec:F1}s", MsrImGuiStyle.StatusWarn);
                    }

                    ImGui.Spacing();

                    // Row 2: Inherited ZFS Pool Topology summary + Hot Spare Bay Selector + zpool Assignment
                    string curPoolKey = MsrStorageArrayMath.SanitizePoolName(u.ArrayPoolName);
                    string curPoolDisp = MsrStorageArrayMath.FormatPoolDisplayName(curPoolKey);
                    MsrRaidMode poolTargetTopo = MsrHypervisorEngine.GetStoragePoolVdevMode(snap.ScopeId, grp.GroupName, curPoolKey);
                    bool underWidth = u.ArrayMode != poolTargetTopo && u.HealthySsdCount < MsrStorageArrayMath.GetMinLogicalMembers(poolTargetTopo);

                    MsrKit.CellAlignText();
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "VDEV Topology:");
                    ImGui.SameLine(0f, 6f);
                    MsrImGuiWidgets.Badge(MsrStorageArrayMath.FormatRaidGeometryShort(u.ArrayMode, memCnt),
                        u.ArrayMode == MsrRaidMode.Jbod ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.AccentCyan);
                    if (underWidth)
                    {
                        ImGui.SameLine(0f, 6f);
                        MsrImGuiWidgets.TextColored(
                            MsrImGuiStyle.StatusWarn,
                            $"(Insert {MsrStorageArrayMath.GetMinLogicalMembers(poolTargetTopo)}+ SSDs to auto-promote to {MsrStorageArrayMath.FormatRaidModeShort(poolTargetTopo)})");
                    }
                    else
                    {
                        ImGui.SameLine(0f, 6f);
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, $"inherited from '{curPoolDisp}'");
                    }

                    // Hot Spare selector
                    if (u.ArrayMode != MsrRaidMode.Jbod)
                    {
                        MsrStorageArrayState liveArr = MsrHypervisorEngine.GetStorageArrayState(u.ReferenceId);
                        ImGui.SameLine(0f, 16f);
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "Hot Spare:");
                        ImGui.SameLine(0f, 6f);
                        string spareLbl = u.ArraySpareBayIndex >= 0 ? $"Bay {u.ArraySpareBayIndex + 1}" : "None";
                        ImGui.SetNextItemWidth(122f);
                        if (!ctx.ViewOnly && ImGui.BeginCombo("##DrwSpareCombo", spareLbl))
                        {
                            if (ImGui.Selectable("None (Clear)##sp_clr", u.ArraySpareBayIndex < 0))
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
                                    ? $"Bay {b + 1} (T{ss.InstalledTier} · Current)##sp_{b}"
                                    : shrinksMembers
                                        ? $"Bay {b + 1} (T{ss.InstalledTier} -> {spProjTb:F0}T {MsrStorageArrayMath.FormatRaidModeShort(u.ArrayMode)})##sp_{b}"
                                        : $"Bay {b + 1} (T{ss.InstalledTier} · {MsrStorageArrayMath.FormatBayRoleShort(ss.BayRole)})##sp_{b}";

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
                    bool canDrainAndMoveHere = !vdevHasData || u.IsDraining ||
                                               (_healthySiblings.Count > 0 && (u.ArrayLiveUsedTb <= 0.05f || sumSiblingsFreePhys >= u.ArrayLiveUsedTb - 0.05f));
                    string comboPreview = u.IsDraining && u.ArrayHasPendingPoolMove
                        ? $"-> {MsrStorageArrayMath.FormatPoolDisplayName(u.ArrayPendingPoolMoveTarget)}"
                        : curPoolDisp;
                    float drwPoolComboW = Mathf.Ceil(Mathf.Max(
                        ImGui.CalcTextSize(MsrStorageArrayMath.DefaultPoolLabel).x,
                        ImGui.CalcTextSize(comboPreview).x) + MsrImGuiWidgets.FrameHeight + 22f);
                    float poolSelW = ImGui.CalcTextSize("zpool:").x + 6f + drwPoolComboW;
                    if (drawerRightEdge - (ImGui.GetItemRectMax().x + 16f) < poolSelW)
                        ImGui.Spacing();
                    else
                        ImGui.SameLine(0f, 16f);

                    MsrKit.CellAlignText();
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "zpool:");
                    ImGui.SameLine(0f, 6f);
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
                                    ? $"Drain & Move -> {MsrStorageArrayMath.DefaultPoolLabel}##drwp_def"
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
                                        ? $"Draining '{u.DisplayName}' in '{curPoolDisp}' -> auto-moving to {MsrStorageArrayMath.DefaultPoolLabel}."
                                        : $"Moved empty VDEV '{u.DisplayName}' -> {MsrStorageArrayMath.DefaultPoolLabel}.",
                                    MsrImGuiStyle.AccentCyan,
                                    ref localFeedback);
                            }
                            for (int pi = 0; pi < _knownCustomPools.Count; pi++)
                            {
                                string cPool = _knownCustomPools[pi];
                                bool isThis = string.Equals(curPoolKey, cPool, StringComparison.OrdinalIgnoreCase);
                                string cLbl = isThis
                                    ? $"{cPool} (current)##drwp_{pi}"
                                    : (vdevHasData ? $"Drain & Move -> {cPool}##drwp_{pi}" : $"{cPool}##drwp_{pi}");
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
                                            ? $"Draining '{u.DisplayName}' in '{curPoolDisp}' -> auto-moving to ZFS Pool '{cPool}'."
                                            : $"Moved empty VDEV '{u.DisplayName}' -> ZFS Pool '{cPool}'.",
                                        MsrImGuiStyle.AccentCyan,
                                        ref localFeedback);
                                }
                            }
                            ImGui.Separator();
                            string newOptLbl = vdevHasData
                                ? "+ New ZFS Pool (Drain & Move)...##drwp_new"
                                : "+ New ZFS Pool...##drwp_new";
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
                                    ? $"Locked: '{u.DisplayName}' holds ZVOL data and has no active sibling VDEVs in '{curPoolDisp}' to absorb it — use 'Drain...' on '{curPoolDisp}' to migrate ZVOLs instead."
                                    : $"Locked: Siblings in '{curPoolDisp}' only have {sumSiblingsFreePhys:F1} TB free (need {u.ArrayLiveUsedTb:F1} TB) to Drain & Move '{u.DisplayName}'.";
                                MsrImGuiWidgets.SetHoverHint(lockTip, MsrHintTone.Warn, "ZPOOL LOCKED");
                            }
                        }
                        else if (vdevHasData && ImGui.IsItemHovered())
                        {
                            MsrImGuiWidgets.SetHoverHint(
                                $"Drain & Move: evacuates {u.ArrayLiveUsedTb:F1} TB onto sibling VDEVs in '{curPoolDisp}' ({sumSiblingsFreePhys:F1} TB free), then automatically moves '{u.DisplayName}' to the selected zpool.",
                                MsrHintTone.Info, "DRAIN & MOVE");
                        }
                    }
                    else
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, curPoolDisp);
                    }

                    ImGui.Spacing();

                    // Row 3: 8-Bay Interactive NVMe Schematic
                    float uLoad = MsrHypervisorEngine.GetUnitLoad(u.ReferenceId);
                    MsrServerBaySchematics.DrawStorageDriveBays(u, rackActive, uLoad, rightInset: padR);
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

            if (unfilteredDefaultCount > 0 || _knownCustomPools.Count == 0)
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
                if (u.ArraySanIoDelayMs > b.WorstDelayMs)
                    b.WorstDelayMs = u.ArraySanIoDelayMs;

                if (!rackOnline || u.ArrayHealth == MsrArrayHealth.Offline) b.HasOfflineVdev = true;
                else if (u.ArrayHealth == MsrArrayHealth.Degraded) b.HasDegradedVdev = true;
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

            // Populate whole Pool-level ZVOL dataset rows (1 unified ZVOL row per contract/R&D in each zpool!)
            PopulatePoolZvolDatasets(snap, grp.GroupName);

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
            List<MsrActiveContract> contracts = MsrHypervisorEngine.GetContractsForSnapshot(snap);
            if (contracts != null)
            {
                for (int ci = 0; ci < contracts.Count; ci++)
                {
                    MsrActiveContract c = contracts[ci];
                    if (c == null || c.VolumeExtents == null || c.VolumeExtents.Count == 0) continue;
                    if (!string.Equals(c.GroupName, groupName, StringComparison.OrdinalIgnoreCase)) continue;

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
                            IsQuiesced = anyQuiesced
                        });
                    }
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
                    }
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
            b.HasResilveringVdev = false;
            b.HasInitializingVdev = false;
            b.HasUnderWidthVdev = false;
            b.HasFullVdev = false;
            b.HasAlert = false;
            return b;
        }

        private static bool HasVdevHostedData(MsrUnitSnapshot u)
        {
            if (u == null) return false;
            return u.ArrayLiveUsedTb > 0.01f ||
                   u.ArrayAllocatedTb > 0.01f ||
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
                return $"{poolLabel} ({emptyCnt} empty · {drainCnt} Drain & Move{skip})";
            if (drainCnt > 0)
                return $"{poolLabel} (Drain & Move {drainCnt}{skip})";
            return $"{poolLabel} ({emptyCnt} move{skip})";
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

        private void BuildFilteredMembers()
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
                   u.ArraySanIoDelayMs > 6f;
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

        private static (string text, Vector4 color, string hint) ResolveArrayRowStatus(MsrRackSnapshot rack, MsrUnitSnapshot u)
        {
            if (rack != null && (!rack.IsOnline || rack.IsHalted))
            {
                (string rst, Vector4 rcol) = MsrConsoleFormatters.GetRackStatus(rack);
                return (rst, rcol, "Parent 12U Rack power or thermal halt.");
            }
            if (u.IsDraining)
            {
                if (u.ArrayHasPendingPoolMove)
                {
                    string dstDisp = MsrStorageArrayMath.FormatPoolDisplayName(u.ArrayPendingPoolMoveTarget);
                    return ($"MOVE {u.MaintenanceDrainProgress01 * 100f:F0}%", MsrImGuiStyle.AccentCyan,
                        $"Drain & Move: evacuating blocks inside current zpool -> auto-moving to '{dstDisp}' once empty ({u.MaintenanceDrainProgress01 * 100f:F0}%). Click 'Cancel' to abort.");
                }
                return ($"DRAIN {u.MaintenanceDrainProgress01 * 100f:F0}%", MsrImGuiStyle.AccentCyan,
                    "Evacuating ZVOL blocks across active sibling VDEVs before entering Maintenance Mode.");
            }
            if (u.IsInMaintenance)
                return ("MAINT", MsrImGuiStyle.StatusWarn,
                    u.ArrayHostedVolumeCount > 0
                        ? "In Maintenance Mode (ZVOL blocks quiesced — click 'Evacuate VDEV' or swap SSDs before resuming)."
                        : "In Maintenance Mode (0 blocks — safe for SSD swap or wrench removal).");
            if (u.ArrayHealth == MsrArrayHealth.Offline)
                return ("FAULTED", MsrImGuiStyle.StatusErr, "Too many failed/missing member SSDs — replace drives and resync affected ZVOLs.");
            if (u.ArrayHealth == MsrArrayHealth.Rebuilding || u.ArrayRebuildingBayIndex >= 0)
            {
                if (u.ArrayRebuildingBayIndex == MsrStorageArrayState.VdevFormatInitIndex)
                    return ($"INIT {u.ArrayRebuildProgress01 * 100f:F0}%", MsrImGuiStyle.AccentCyan,
                        "OpenZFS VDEV initialization (formatting drives & parity metadata — unavailable for ZVOL placement until 100%).");
                return ($"RESILV {u.ArrayRebuildProgress01 * 100f:F0}%", MsrImGuiStyle.AccentCyan,
                    u.ArrayRebuildingBayIndex == MsrStorageArrayState.ParityInitRebuildIndex
                        ? "OpenZFS online parity / mirror initialization (live blocks only)."
                        : $"OpenZFS live-block resilvering onto Bay {u.ArrayRebuildingBayIndex + 1}.");
            }
            if (u.ArrayIsSanFull)
                return ("VDEV FULL", MsrImGuiStyle.StatusErr, "Physical VDEV capacity is 100% full — add a 2U VDEV shelf to expand the zpool.");
            if (rack != null && rack.ThermalStatus == MsrThermalStatus.Throttling)
                return ("THROTTLE", MsrImGuiStyle.StatusWarn, "Parent 12U Rack is thermally throttling — improve cooling.");
            if (u.ArrayHealth == MsrArrayHealth.Degraded)
                return ("DEGRADED", MsrImGuiStyle.StatusWarn, "VDEV lost redundancy — insert replacement SSD or assign a Hot Spare.");
            if (u.FailedDriveCount > 0)
                return (u.ArrayEvictedFailedBayMask != 0 ? "EVICTED SSD" : "SSD FAULT", MsrImGuiStyle.StatusWarn,
                    "0% SMART dead SSD seated in bay — pull dead SSD to recycle and insert a healthy replacement.");
            if (u.WarnDriveCount > 0)
                return ("SMART WARN", MsrImGuiStyle.StatusWarn, $"SSD wearing low ({u.WorstDriveHealthPct}% SMART remaining) — prepare replacement.");
            if (u.SsdCount == 0)
                return ("EMPTY", MsrImGuiStyle.TextMuted, "No NVMe SSDs installed in the 8 front bays.");

            float effU = u.ArrayUsableTb > 0.01f ? u.ArrayUsableTb : u.Specs.StorageTb;
            if (effU > 0.01f && (u.ArrayLiveUsedTb / effU) >= MsrStorageArrayMath.ZfsCowOptimalCeilingFrac)
                return ("LOW SLACK", MsrImGuiStyle.StatusWarn, "Above 80% OpenZFS Copy-on-Write metaslab line — add a 2U VDEV shelf to keep 0 ms write latency.");
            return ("ONLINE", MsrImGuiStyle.StatusOk, null);
        }
    }
}
