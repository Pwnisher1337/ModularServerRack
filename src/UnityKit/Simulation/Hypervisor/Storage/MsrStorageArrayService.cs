using System;
using System.Collections.Generic;
using Assets.Scripts;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Authoritative hardware RAID evaluator, logical member geometry manager, two-tier Hot Spare
    /// auto-promoter (0.5 s immediate in-place 0% vs 8.0 s manual empty-bay pull grace),
    /// online resilvering engine, and WAN volume recovery service.
    /// </summary>
    internal static class MsrStorageArrayService
    {
        public const float EmptyBaySpareDelaySec = MsrStorageArrayMath.EmptyBaySpareDelaySec;

        internal static readonly byte[] BayTierScratch = new byte[8];
        internal static readonly bool[] BayOccScratch = new bool[8];
        internal static readonly bool[] BayHealthyScratch = new bool[8];
        internal static readonly long[] BayRefScratch = new long[8];
        internal static readonly byte[] BaySmartScratch = new byte[8];

        internal static void ReadServerSlots(MsrStorageServer srv, MsrStorageArrayState arr, bool forceUnityRead = false)
        {
            if (!forceUnityRead && srv != null && arr != null &&
                srv.BayStateRevision != 0 && arr.CachedBayStateRevision == srv.BayStateRevision)
            {
                for (int b = 0; b < 8; b++)
                {
                    BayTierScratch[b] = arr.LastBayTier[b];
                    BayOccScratch[b] = arr.LastBayOccupied[b];
                    BayHealthyScratch[b] = arr.LastBayHealthy[b];
                    BayRefScratch[b] = arr.LastBayDriveRefId[b];
                    BaySmartScratch[b] = arr.LastBaySmartPct[b];
                }
                return;
            }

            for (int b = 0; b < 8; b++)
            {
                BayTierScratch[b] = 0;
                BayOccScratch[b] = false;
                BayHealthyScratch[b] = false;
                BayRefScratch[b] = 0L;
                BaySmartScratch[b] = 0;
            }

            if (srv == null || srv.Slots == null) return;
            int count = Math.Min(srv.Slots.Count, MsrStorageServer.DriveBayCount);
            for (int b = 0; b < count; b++)
            {
                if (!(srv.Slots[b]?.Get() is MsrComponentItem drive) || drive.Kind != MsrComponentKind.Drive)
                    continue;
                BayOccScratch[b] = true;
                BayTierScratch[b] = (byte)Mathf.Clamp(drive.Tier, 1, 4);
                BayHealthyScratch[b] = !drive.IsDriveFailed;
                BayRefScratch[b] = drive.ReferenceId;
                BaySmartScratch[b] = (byte)drive.SmartHealthPct;
            }

            if (arr != null)
            {
                for (int b = 0; b < 8; b++)
                {
                    arr.LastBayTier[b] = BayTierScratch[b];
                    arr.LastBayOccupied[b] = BayOccScratch[b];
                    arr.LastBayHealthy[b] = BayHealthyScratch[b];
                    arr.LastBayDriveRefId[b] = BayRefScratch[b];
                    arr.LastBaySmartPct[b] = BaySmartScratch[b];
                }
                arr.CachedBayStateRevision = srv.BayStateRevision;
            }
        }

        internal static bool HasAnyUnassignedHealthyDrive(MsrStorageArrayState arr)
        {
            for (int b = 0; b < 8; b++)
            {
                if (arr.BayRoles[b] == MsrBayRole.Unassigned && arr.LastBayOccupied[b] && arr.LastBayHealthy[b])
                    return true;
            }
            return false;
        }

        internal static void PushMirrorIfChanged(MsrStorageServer srv, MsrStorageArrayState arr, bool rackOnline)
        {
            if (srv == null || arr == null) return;
            MsrStorageUnitArrayMirror newMirror = arr.BuildMirror();
            if (!srv.ArrayMirror.EqualsMirror(in newMirror))
            {
                srv.ArrayMirror = newMirror;
                srv.InvalidateCapacityCache();
                srv.RefreshDriveFaultVisuals(rackOnline);
                if (srv.TryGetMountedRack(out MsrRack12U rack) && rack != null)
                    rack.RefreshStorageRebuildFlag();
                MsrRack12U.BumpHardwareRevision();
            }
        }

        public static void EnsureArrayEvaluatedForCommand(MsrStorageServer srv)
        {
            if (srv == null || srv.IsBeingDestroyed) return;
            MsrStorageArrayState arr = MsrHypervisorContext.GetOrCreateStorageArray(srv.ReferenceId);
            ReadServerSlots(srv, arr, forceUnityRead: true);
            MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(arr, BayTierScratch, BayOccScratch, BayHealthyScratch);
            bool rackOnline = srv.IsHostedRackOnline();
            PushMirrorIfChanged(srv, arr, rackOnline);
        }

        public static void OnDriveHealthThresholdChanged(MsrStorageServer srv, bool rackOnline)
        {
            if (srv == null || srv.IsBeingDestroyed) return;
            MsrStorageArrayState arr = MsrHypervisorContext.GetOrCreateStorageArray(srv.ReferenceId);
            ReadServerSlots(srv, arr, forceUnityRead: true);
            MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(arr, BayTierScratch, BayOccScratch, BayHealthyScratch);
            MsrStorageRebuildService.TryImmediateSparePromotion(arr);
            MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(arr, BayTierScratch, BayOccScratch, BayHealthyScratch);
            PushMirrorIfChanged(srv, arr, rackOnline);
        }

        internal static void ResetDeadVdevMetadataToEmpty(MsrStorageArrayState arr)
        {
            if (arr == null) return;
            arr.MemberCount = 0;
            arr.SpareBayIndex = -1;
            arr.EvictedFailedBayMask = 0;
            arr.ProactivePullBayMask = 0;
            arr.SpareDelaySec = 0f;
            arr.RebuildingBayIndex = -1;
            arr.RebuildingDriveRefId = 0L;
            arr.RebuildDoneGb = 0f;
            arr.RebuildTotalGb = 0f;
            arr.IsProactiveRebuild = false;
            arr.LastRebuildRateGBps = 0f;
            for (int m = 0; m < 8; m++)
            {
                arr.LogicalMemberBays[m] = -1;
                arr.LastKnownMemberTiers[m] = 0;
            }
        }

        internal static bool MarkHostedExtentsLostForServer(long storageRefId)
        {
            if (storageRefId == 0L) return false;
            bool anyFlagged = false;
            for (int ci = 0; ci < MsrHypervisorContext.ActiveContracts.Count; ci++)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[ci];
                for (int ei = 0; ei < c.VolumeExtents.Count; ei++)
                {
                    MsrVolumeExtent ext = c.VolumeExtents[ei];
                    if (ext.StorageRefId == storageRefId && !ext.NeedsResync)
                    {
                        ext.NeedsResync = true;
                        ext.MovingToStorageRefId = 0L;
                        ext.MovingToBayMask = 0;
                        ext.MoveDoneGb = 0f;
                        ext.MoveTotalGb = 0f;
                        ext.LastMoveRateGBps = 0f;
                        anyFlagged = true;
                    }
                }
            }
            foreach (var kv in MsrHypervisorContext.RdVolumeExtentsByGroup)
            {
                var rlist = kv.Value;
                if (rlist == null) continue;
                for (int ei = 0; ei < rlist.Count; ei++)
                {
                    MsrVolumeExtent ext = rlist[ei];
                    if (ext.StorageRefId == storageRefId && !ext.NeedsResync)
                    {
                        ext.NeedsResync = true;
                        ext.MovingToStorageRefId = 0L;
                        ext.MovingToBayMask = 0;
                        ext.MoveDoneGb = 0f;
                        ext.MoveTotalGb = 0f;
                        ext.LastMoveRateGBps = 0f;
                        anyFlagged = true;
                    }
                }
            }
            if (anyFlagged)
                MsrHypervisorContext.StateRevision++;
            return anyFlagged;
        }

        public static void OnPhysicalDriveRemoved(MsrStorageServer srv, int bayIdx, bool wasHealthy)
        {
            if (srv == null || bayIdx < 0 || bayIdx >= 8) return;
            if (!MsrHypervisorContext.StorageArraysByRefId.TryGetValue(srv.ReferenceId, out MsrStorageArrayState arr) || arr == null)
                return;

            byte bit = (byte)(1 << bayIdx);
            arr.PendingWriteGbByBay[bayIdx] = 0f; // Never leak removed drive's queued writes onto a fresh replacement SSD
            bool removedEvicted = (arr.EvictedFailedBayMask & bit) != 0;
            if (removedEvicted)
                arr.EvictedFailedBayMask &= (byte)~bit;

            if (arr.SpareBayIndex == bayIdx)
                arr.SpareBayIndex = -1;

            bool wasRebuildingBay = arr.RebuildingBayIndex == bayIdx;
            if (wasRebuildingBay || arr.IsVdevFormatInit)
            {
                arr.RebuildingBayIndex = -1;
                arr.RebuildingDriveRefId = 0L;
                arr.RebuildDoneGb = 0f;
                arr.RebuildTotalGb = 0f;
                arr.IsProactiveRebuild = false;
                arr.LastRebuildRateGBps = 0f;
            }

            if (arr.Mode != MsrRaidMode.Jbod)
            {
                int logSlot = arr.GetLogicalMemberSlot(bayIdx);
                if (logSlot >= 0)
                {
                    arr.LogicalMemberBays[logSlot] = -1; // Never shrink MemberCount!
                    if (wasHealthy && !wasRebuildingBay)
                        arr.ProactivePullBayMask |= bit;
                    if (arr.SpareBayIndex >= 0 && !arr.IsAnyRebuildActive)
                        arr.SpareDelaySec = EmptyBaySpareDelaySec;
                }
            }
            else if (MsrHypervisorContext.WorldLoadGraceRemainingSec <= 0f &&
                     srv.IsHostedRackOnline() &&
                     MsrHypervisorContext.GetHostMaintenanceState(srv.ReferenceId) != MsrHostMaintenanceState.InMaintenance)
            {
                // JBOD live hot-pull: flag any active contract extent using this bay immediately
                // (so 1-click hot-swap onto a live JBOD drive still detects data loss unless evacuated or in Maintenance Mode first).
                for (int ci = 0; ci < MsrHypervisorContext.ActiveContracts.Count; ci++)
                {
                    MsrActiveContract c = MsrHypervisorContext.ActiveContracts[ci];
                    for (int ei = 0; ei < c.VolumeExtents.Count; ei++)
                    {
                        MsrVolumeExtent ext = c.VolumeExtents[ei];
                        if (ext.StorageRefId == srv.ReferenceId && (ext.BayMask & bit) != 0)
                            ext.NeedsResync = true;
                    }
                }
                foreach (var kv in MsrHypervisorContext.RdVolumeExtentsByGroup)
                {
                    var rlist = kv.Value;
                    if (rlist == null) continue;
                    for (int ei = 0; ei < rlist.Count; ei++)
                    {
                        MsrVolumeExtent ext = rlist[ei];
                        if (ext.StorageRefId == srv.ReferenceId && (ext.BayMask & bit) != 0)
                            ext.NeedsResync = true;
                    }
                }
            }

            ReadServerSlots(srv, arr, forceUnityRead: true);
            MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(arr, BayTierScratch, BayOccScratch, BayHealthyScratch);

            bool liveLossAllowed = MsrHypervisorContext.WorldLoadGraceRemainingSec <= 0f &&
                                   srv.IsHostedRackOnline() &&
                                   MsrHypervisorContext.GetHostMaintenanceState(srv.ReferenceId) != MsrHostMaintenanceState.InMaintenance;
            if (arr.Mode != MsrRaidMode.Jbod && arr.Health == MsrArrayHealth.Offline)
            {
                // Fault tolerance exceeded on a live RAIDZ / Mirrors VDEV: immediately mark hosted extents lost
                // so inserting fresh blank SSDs within the same tick can never bypass WAN Resync recovery.
                if (liveLossAllowed)
                    MarkHostedExtentsLostForServer(srv.ReferenceId);

                // Once all 8 bays are physically empty, clear the dead VDEV geometry so the chassis cleanly
                // enters Empty state and automatically initializes fresh SSDs when they are inserted.
                if (MsrHypervisorContext.WorldLoadGraceRemainingSec <= 0f)
                {
                    bool anyOccupied = false;
                    for (int b = 0; b < 8; b++)
                    {
                        if (BayOccScratch[b]) { anyOccupied = true; break; }
                    }
                    if (!anyOccupied)
                    {
                        ResetDeadVdevMetadataToEmpty(arr);
                        MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(arr, BayTierScratch, BayOccScratch, BayHealthyScratch);
                        MsrHypervisorContext.StateRevision++;
                    }
                }
            }

            PushMirrorIfChanged(srv, arr, srv.IsHostedRackOnline());
        }

        /// <summary>
        /// Pass 1 (before ReconcileAllVolumes): clears tick telemetry, reads physical SSD bays,
        /// evaluates RAID geometry/health/usable TB/IO, and pushes mirror changes to MsrStorageServer.
        /// </summary>
        public static void EvaluateArrayGeometryAndHealth(List<MsrNetworkBucket> buckets)
        {
            if (buckets == null) return;

            for (int b = 0; b < buckets.Count; b++)
            {
                MsrNetworkBucket net = buckets[b];
                if (net == null) continue;

                for (int r = 0; r < net.Racks.Count; r++)
                {
                    MsrRack12U rack = net.Racks[r];
                    if (rack == null || rack.IsBeingDestroyed || rack.IsCursor || rack.RailBoard?.Structures == null)
                        continue;

                    bool rackOnline = rack.IsEffectivelyOnline;
                    var structs = rack.RailBoard.Structures;

                    for (int i = 0; i < structs.Count; i++)
                    {
                        if (!(structs[i] is MsrStorageServer srv) || srv.IsBeingDestroyed)
                            continue;

                        MsrStorageArrayState arr = MsrHypervisorContext.GetOrCreateStorageArray(srv.ReferenceId);
                        arr.ClearTickTelemetry();
                        arr.IsOnlineThisTick = rackOnline;
                        arr.ActiveScopeId = rackOnline ? net.ScopeId : 0L;
                        arr.ActiveGroupName = rackOnline ? MsrServerGroups.SanitizeGroupName(srv.HostGroupName) : string.Empty;
                        arr.HasActiveBucketStamp = true;
                        arr.LastRebuildRateGBps = 0f;

                        ReadServerSlots(srv, arr);
                        MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(arr, BayTierScratch, BayOccScratch, BayHealthyScratch);
                        PushMirrorIfChanged(srv, arr, rackOnline);
                        net.UnitCapByRefId[srv.ReferenceId] = srv.ComputeHostCapacity();
                    }
                }

                RefreshBucketGroupStorageTotals(net);
            }
        }

        /// <summary>
        /// Pass 2 (after ReconcileAllVolumes so LiveUsedTb is populated for this tick):
        /// handles manual replacement binding, two-tier Hot Spare auto-promotion, auto-spare re-arming,
        /// and online resilvering (pause-on-power-loss; never falsely completes at 0 s).
        /// </summary>
        public static void StepArraySparesAndRebuilds(List<MsrNetworkBucket> buckets, float dt)
        {
            if (buckets == null) return;

            for (int b = 0; b < buckets.Count; b++)
            {
                MsrNetworkBucket net = buckets[b];
                if (net == null || net.HasPendingBridgeMerge) continue;
                bool anyChanged = false;

                for (int r = 0; r < net.Racks.Count; r++)
                {
                    MsrRack12U rack = net.Racks[r];
                    if (rack == null || rack.IsBeingDestroyed || rack.IsCursor || rack.RailBoard?.Structures == null)
                        continue;

                    bool rackOnline = rack.IsEffectivelyOnline;
                    if (!rackOnline) continue;
                    var structs = rack.RailBoard.Structures;

                    for (int i = 0; i < structs.Count; i++)
                    {
                        if (!(structs[i] is MsrStorageServer srv) || srv.IsBeingDestroyed)
                            continue;

                        MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(srv.ReferenceId);
                        if (arr == null)
                            continue;

                        int cachedOcc = 0;
                        int cachedHealthy = 0;
                        int cachedFailed = 0;
                        for (int kb = 0; kb < 8; kb++)
                        {
                            if (!arr.LastBayOccupied[kb]) continue;
                            cachedOcc++;
                            if (arr.LastBayHealthy[kb] && (arr.EvictedFailedBayMask & (1 << kb)) == 0)
                                cachedHealthy++;
                            else
                                cachedFailed++;
                        }

                        // Heal already-saved Offline VDEV shelves that have 0 disks installed back to clean Empty state
                        if (arr.Health == MsrArrayHealth.Offline && cachedOcc == 0 && MsrHypervisorContext.WorldLoadGraceRemainingSec <= 0f)
                        {
                            ReadServerSlots(srv, arr, forceUnityRead: true);
                            bool stillEmpty = true;
                            for (int kb = 0; kb < 8; kb++)
                                if (BayOccScratch[kb]) { stillEmpty = false; break; }
                            if (stillEmpty)
                            {
                                if (MsrHypervisorContext.GetHostMaintenanceState(srv.ReferenceId) != MsrHostMaintenanceState.InMaintenance)
                                    MarkHostedExtentsLostForServer(srv.ReferenceId);
                                ResetDeadVdevMetadataToEmpty(arr);
                                MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(arr, BayTierScratch, BayOccScratch, BayHealthyScratch);
                                PushMirrorIfChanged(srv, arr, rackOnline);
                                net.UnitCapByRefId[srv.ReferenceId] = srv.ComputeHostCapacity();
                                anyChanged = true;
                                continue;
                            }
                        }

                        // Check if this VDEV shelf needs automatic OpenZFS pool topology inheritance, width expansion,
                        // or recovery from Offline/Empty once dead disks have been removed and replaced with healthy SSDs.
                        bool needsZfsTopoSync = false;
                        MsrRaidMode targetVdevMode = arr.Mode;
                        if (!string.IsNullOrEmpty(arr.ActiveGroupName) &&
                            (!arr.IsAnyRebuildActive || arr.IsVdevFormatInit) &&
                            arr.ActiveLogicalFaults == 0 &&
                            arr.EvictedFailedBayMask == 0 &&
                            (arr.Health == MsrArrayHealth.Optimal || arr.Health == MsrArrayHealth.Empty || arr.Mode == MsrRaidMode.Jbod || arr.IsVdevFormatInit))
                        {
                            if (cachedHealthy > 0)
                            {
                                MsrRaidMode poolTopo = MsrHypervisorContext.GetStoragePoolVdevMode(net.ScopeId, arr.ActiveGroupName, arr.PoolName);
                                targetVdevMode = MsrStorageTopologyMath.ResolveBestAchievableVdevMode(poolTopo, cachedHealthy);
                                if (arr.Mode != targetVdevMode || arr.Health == MsrArrayHealth.Empty)
                                {
                                    needsZfsTopoSync = true;
                                }
                                else if (targetVdevMode != MsrRaidMode.Jbod &&
                                         (!arr.AutoAssignReplacementAsSpare || arr.SpareBayIndex >= 0) &&
                                         HasAnyUnassignedHealthyDrive(arr))
                                {
                                    int nonSpareHealthy = cachedHealthy - (arr.SpareBayIndex >= 0 ? 1 : 0);
                                    bool canGrow = targetVdevMode == MsrRaidMode.Raid10
                                        ? (nonSpareHealthy / 2 > arr.MemberCount / 2)
                                        : (nonSpareHealthy > arr.MemberCount);
                                    if (canGrow)
                                        needsZfsTopoSync = true;
                                }
                                else if (arr.IsVdevFormatInit && targetVdevMode == MsrRaidMode.Jbod && cachedHealthy > arr.MemberCount)
                                {
                                    needsZfsTopoSync = true;
                                }
                            }
                        }
                        else if (arr.Health == MsrArrayHealth.Offline &&
                                 !arr.IsAnyRebuildActive &&
                                 cachedFailed == 0 &&
                                 arr.EvictedFailedBayMask == 0 &&
                                 cachedHealthy > 0 &&
                                 MsrHypervisorContext.WorldLoadGraceRemainingSec <= 0f)
                        {
                            bool allOldMembersGone = arr.ActiveLogicalMembers == 0;
                            bool allSlotsReplaced = arr.MemberCount > 0 && cachedHealthy >= arr.MemberCount;
                            bool inMaintSwap = MsrHypervisorContext.GetHostMaintenanceState(srv.ReferenceId) == MsrHostMaintenanceState.InMaintenance;
                            if (allOldMembersGone || allSlotsReplaced || inMaintSwap)
                            {
                                MsrRaidMode desiredTopo = !string.IsNullOrEmpty(arr.ActiveGroupName)
                                    ? MsrHypervisorContext.GetStoragePoolVdevMode(net.ScopeId, arr.ActiveGroupName, arr.PoolName)
                                    : arr.Mode;
                                targetVdevMode = MsrStorageTopologyMath.ResolveBestAchievableVdevMode(desiredTopo, cachedHealthy);
                                needsZfsTopoSync = true;
                            }
                        }

                        if (!needsZfsTopoSync && !arr.IsVdevFormatInit && (arr.Mode == MsrRaidMode.Jbod || arr.Health == MsrArrayHealth.Offline))
                            continue;

                        // Fast-path: optimal arrays matching zpool topology with no active rebuild and no pending auto-spare work need zero Pass-2 re-evaluation!
                        if (!needsZfsTopoSync &&
                            !arr.IsAnyRebuildActive &&
                            arr.Health == MsrArrayHealth.Optimal &&
                            arr.ActiveLogicalFaults == 0 &&
                            (!arr.AutoAssignReplacementAsSpare || arr.SpareBayIndex >= 0 || !HasAnyUnassignedHealthyDrive(arr)))
                        {
                            continue;
                        }

                        ReadServerSlots(srv, arr);
                        float prevUsableTb = arr.UsableTb;
                        float prevEffIo = arr.EffectiveIoGbps;
                        MsrStorageUnitArrayMirror prevMirror = srv.ArrayMirror;

                        if (needsZfsTopoSync)
                        {
                            MsrStorageRebuildService.TryAutoSyncVdevToPoolMode(srv, arr, net.ScopeId, targetVdevMode);
                        }

                        // 1. Reconcile fresh drives inserted into empty/failed logical slots (manual swap)
                        MsrStorageRebuildService.ReconcileManualMemberReplacements(arr);

                        // 2. Two-tier Hot Spare auto-promotion (0.5 s immediate in-place 0% vs 8.0 s empty bay pull)
                        if (!arr.IsAnyRebuildActive && arr.SpareBayIndex >= 0)
                        {
                            if (!MsrStorageRebuildService.TryImmediateSparePromotion(arr))
                                MsrStorageRebuildService.TryDelayedEmptyBaySparePromotion(arr, dt);
                        }

                        // 3. Auto-assign replacement drive as new standby Hot Spare if array had a spare before
                        if (arr.AutoAssignReplacementAsSpare && arr.SpareBayIndex < 0 && !arr.IsAnyRebuildActive)
                            MsrStorageRebuildService.TryAutoAssignReplacementAsSpare(arr);

                        MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(arr, BayTierScratch, BayOccScratch, BayHealthyScratch);

                        // 4. Advance active online resilvering (only when rack online!)
                        if (arr.IsAnyRebuildActive)
                        {
                            MsrStorageRebuildService.TickArrayRebuild(arr, dt);
                            MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(arr, BayTierScratch, BayOccScratch, BayHealthyScratch);
                        }

                        // Sync updated usable TB / IO back into net bucket maps only when mirror or capacity actually changed
                        PushMirrorIfChanged(srv, arr, rackOnline);
                        if (!srv.ArrayMirror.EqualsMirror(in prevMirror) ||
                            Math.Abs(arr.UsableTb - prevUsableTb) > 0.001f ||
                            Math.Abs(arr.EffectiveIoGbps - prevEffIo) > 0.001f)
                        {
                            net.UnitCapByRefId[srv.ReferenceId] = srv.ComputeHostCapacity();
                            anyChanged = true;
                        }
                    }
                }

                if (anyChanged)
                    RefreshBucketGroupStorageTotals(net);
            }
        }

        internal static void RefreshBucketGroupStorageTotals(MsrNetworkBucket net)
        {
            foreach (var kv in net.StorageByGroup)
            {
                float sumTb = 0f;
                float sumIo = 0f;
                var slist = kv.Value;
                for (int i = 0; i < slist.Count; i++)
                {
                    if (MsrHypervisorContext.GetHostMaintenanceState(slist[i].HostRefId) != MsrHostMaintenanceState.Active)
                        continue;
                    if (net.UnitCapByRefId.TryGetValue(slist[i].HostRefId, out MsrUnitCapacity cap))
                    {
                        sumTb += cap.StorageTb;
                        sumIo += cap.StorageThroughputGbps;
                    }
                }
                net.StorageTbByGroup[kv.Key] = sumTb;
                net.StorageIoByGroup[kv.Key] = sumIo;
            }
        }
    }
}
