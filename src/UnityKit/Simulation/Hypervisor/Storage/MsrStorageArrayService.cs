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

        internal static bool HasLiveUndrainedContractExtents(long storageRefId, byte bayMask = 0xFF)
        {
            if (storageRefId == 0L) return false;
            for (int ci = 0; ci < MsrHypervisorContext.ActiveContracts.Count; ci++)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[ci];
                if (c == null || c.Phase == MsrContractPhase.Completed || c.Phase == MsrContractPhase.Failed) continue;
                for (int ei = 0; ei < c.VolumeExtents.Count; ei++)
                {
                    MsrVolumeExtent ext = c.VolumeExtents[ei];
                    if (ext.StorageRefId == storageRefId && !ext.NeedsResync && (bayMask == 0xFF || (ext.BayMask & bayMask) != 0))
                        return true;
                }
            }
            return false;
        }

        public static bool TryGetStorageDismantleHazard(MsrStorageServer srv, out int liveContractCount)
        {
            liveContractCount = 0;
            if (srv == null || srv.IsCursor || srv.ReferenceId == 0L) return false;
            long refId = srv.ReferenceId;
            for (int ci = 0; ci < MsrHypervisorContext.ActiveContracts.Count; ci++)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[ci];
                if (c == null || c.Phase == MsrContractPhase.Completed || c.Phase == MsrContractPhase.Failed) continue;
                for (int ei = 0; ei < c.VolumeExtents.Count; ei++)
                {
                    MsrVolumeExtent ext = c.VolumeExtents[ei];
                    if (ext.StorageRefId == refId && !ext.NeedsResync)
                    {
                        liveContractCount++;
                        break;
                    }
                }
            }
            return liveContractCount > 0;
        }

        public static bool TryGetSsdPullDataLossHazard(
            MsrStorageServer srv,
            int bayIdx,
            out int affectedContracts,
            out bool anyImmediateBreach)
        {
            affectedContracts = 0;
            anyImmediateBreach = false;
            if (srv == null || srv.IsCursor || srv.ReferenceId == 0L || bayIdx < 0 || bayIdx >= MsrStorageServer.DriveBayCount)
                return false;

            MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(srv.ReferenceId);
            if (arr == null) return false;

            byte bit = (byte)(1 << bayIdx);
            byte t0 = 0, t1 = 0, t2 = 0, t3 = 0, t4 = 0, t5 = 0, t6 = 0, t7 = 0;
            bool h0 = false, h1 = false, h2 = false, h3 = false, h4 = false, h5 = false, h6 = false, h7 = false;
            int remainingOccupied = 0;
            if (srv.Slots != null)
            {
                int cnt = Math.Min(srv.Slots.Count, MsrStorageServer.DriveBayCount);
                for (int b = 0; b < cnt; b++)
                {
                    if (b == bayIdx) continue;
                    byte bt = 0;
                    bool bh = false;
                    if (srv.Slots[b]?.Get() is MsrComponentItem d && d.Kind == MsrComponentKind.Drive)
                    {
                        remainingOccupied++;
                        bt = (byte)Mathf.Clamp(d.Tier, 1, 4);
                        bh = !d.IsDriveFailed;
                    }
                    switch (b)
                    {
                        case 0: t0 = bt; h0 = bh; break;
                        case 1: t1 = bt; h1 = bh; break;
                        case 2: t2 = bt; h2 = bh; break;
                        case 3: t3 = bt; h3 = bh; break;
                        case 4: t4 = bt; h4 = bh; break;
                        case 5: t5 = bt; h5 = bh; break;
                        case 6: t6 = bt; h6 = bh; break;
                        case 7: t7 = bt; h7 = bh; break;
                    }
                }
            }

            bool causesLoss;
            byte checkMask = 0xFF;
            if (arr.Mode == MsrRaidMode.Jbod)
            {
                causesLoss = true;
                checkMask = remainingOccupied == 0 ? (byte)0xFF : bit;
            }
            else
            {
                MsrStorageUnitArrayMirror mir = srv.ArrayMirror;
                MsrStorageArrayMath.ComputeCapacityFromMirror(
                    in mir,
                    t0, t1, t2, t3, t4, t5, t6, t7,
                    h0, h1, h2, h3, h4, h5, h6, h7,
                    out _, out _, out MsrArrayHealth projHealth, out _, out _);
                causesLoss = projHealth == MsrArrayHealth.Offline || remainingOccupied == 0;
            }

            if (!causesLoss) return false;

            long refId = srv.ReferenceId;
            for (int ci = 0; ci < MsrHypervisorContext.ActiveContracts.Count; ci++)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[ci];
                if (c == null || c.Phase == MsrContractPhase.Completed || c.Phase == MsrContractPhase.Failed) continue;
                for (int ei = 0; ei < c.VolumeExtents.Count; ei++)
                {
                    MsrVolumeExtent ext = c.VolumeExtents[ei];
                    if (ext.StorageRefId == refId && !ext.NeedsResync && (checkMask == 0xFF || (ext.BayMask & checkMask) != 0))
                    {
                        affectedContracts++;
                        if (MsrStorageArrayMath.ShouldStorageDataLossFailContractImmediately(
                                MsrStorageDataLossCause.RecklessDrivePull,
                                c.Mode, c.Archetype, c.StrictZeroThrottle,
                                c.BatchForbidInterruptions, c.RequiresBlackBoxL2))
                        {
                            anyImmediateBreach = true;
                        }
                        break;
                    }
                }
            }
            return affectedContracts > 0;
        }

        /// <summary>
        /// Authoritative handler for destructive storage data loss (populated shelf dismantled or live SSD pull past VDEV
        /// fault tolerance). Flags affected extents, aborts migrations targeting a destroyed shelf, rolls back R&amp;D
        /// scratch volumes, and applies severe breach penalties / immediate contract termination with zero double-charging.
        /// </summary>
        internal static bool HandleServerDataLoss(
            long storageRefId,
            string hostName,
            MsrStorageDataLossCause cause,
            byte affectedBayMask = 0xFF)
        {
            if (storageRefId == 0L) return false;
            bool anyAffected = false;
            string cleanHost = string.IsNullOrWhiteSpace(hostName) ? $"Storage #{storageRefId}" : hostName;

            for (int ci = MsrHypervisorContext.ActiveContracts.Count - 1; ci >= 0; ci--)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[ci];
                if (c == null || c.Phase == MsrContractPhase.Completed || c.Phase == MsrContractPhase.Failed)
                    continue;

                // If a destroyed storage server was only the destination of an in-flight cross-cluster migration,
                // abort the migration cleanly without falsely breaching the healthy live source dataset.
                if (cause == MsrStorageDataLossCause.StorageHostDismantled && c.MigrationDestExtents.Count > 0)
                {
                    bool hitDest = false;
                    for (int mi = 0; mi < c.MigrationDestExtents.Count; mi++)
                    {
                        if (c.MigrationDestExtents[mi].StorageRefId == storageRefId)
                        {
                            hitDest = true;
                            break;
                        }
                    }
                    if (hitDest)
                    {
                        c.MigrationDestExtents.Clear();
                        c.MigratingToGroup = string.Empty;
                        c.MigratingToPool = string.Empty;
                        c.MigratingToScopeId = 0L;
                        c.MigratingToVlanId = 1;
                        c.MigrationTotalGb = 0f;
                        c.MigrationDoneGb = 0f;
                        c.LastMigrationRateGBps = 0f;
                        c.MigrationBottleneck = string.Empty;
                        if (c.Phase == MsrContractPhase.Migrating)
                            c.Phase = MsrContractPhase.Running;
                        c.HealthNote = $"Migration aborted: destination '{cleanHost}' was dismantled";
                        anyAffected = true;
                    }
                }

                bool hitLiveExtent = false;
                for (int ei = 0; ei < c.VolumeExtents.Count; ei++)
                {
                    MsrVolumeExtent ext = c.VolumeExtents[ei];
                    if (ext.StorageRefId == storageRefId && !ext.NeedsResync &&
                        (affectedBayMask == 0xFF || (ext.BayMask & affectedBayMask) != 0))
                    {
                        ext.NeedsResync = true;
                        ext.MovingToStorageRefId = 0L;
                        ext.MovingToBayMask = 0;
                        ext.MoveDoneGb = 0f;
                        ext.MoveTotalGb = 0f;
                        ext.LastMoveRateGBps = 0f;
                        hitLiveExtent = true;
                    }
                }

                if (!hitLiveExtent) continue;
                anyAffected = true;

                MsrContractBillingService.ApplyStorageDataLossPenalty(
                    c, cause, cleanHost, out bool contractFailed, out _, out _);
                if (contractFailed)
                    MsrHypervisorContext.ActiveContracts.RemoveAt(ci);
            }

            foreach (var kv in MsrHypervisorContext.RdVolumeExtentsByGroup)
            {
                List<MsrVolumeExtent> rlist = kv.Value;
                if (rlist == null || rlist.Count == 0) continue;

                float removedWeight = 0f;
                for (int ei = rlist.Count - 1; ei >= 0; ei--)
                {
                    MsrVolumeExtent ext = rlist[ei];
                    if (ext.StorageRefId == storageRefId && !ext.NeedsResync &&
                        (affectedBayMask == 0xFF || (ext.BayMask & affectedBayMask) != 0))
                    {
                        anyAffected = true;
                        if (cause == MsrStorageDataLossCause.StorageHostDismantled)
                        {
                            removedWeight += ext.ShareWeight;
                            rlist.RemoveAt(ei);
                        }
                        else
                        {
                            ext.NeedsResync = true;
                            ext.MovingToStorageRefId = 0L;
                            ext.MovingToBayMask = 0;
                            ext.MoveDoneGb = 0f;
                            ext.MoveTotalGb = 0f;
                            ext.LastMoveRateGBps = 0f;
                        }
                    }
                }

                if (removedWeight > 0.001f)
                {
                    MsrResearchEngine.OnRdScratchVolumeLost(kv.Key, Math.Min(1f, removedWeight));
                    if (rlist.Count > 0)
                        MsrStorageVolumeScheduler.NormalizeShareWeights(rlist);
                }
            }

            if (anyAffected)
            {
                MsrHypervisorContext.TickAccumulator = MsrHypervisorContext.TickIntervalSeconds;
                MsrHypervisorContext.StateRevision++;
                MsrHypervisorContext.RequestImmediateNetworkSync();
            }
            return anyAffected;
        }

        public static void OnStorageServerDestroyed(MsrStorageServer srv)
        {
            if (srv == null || srv.IsCursor || srv.ReferenceId == 0L) return;
            if (!GameManager.RunSimulation || GameManager.GameState != Assets.Scripts.GridSystem.GameState.Running)
                return;
            if (MsrHypervisorContext.WorldLoadGraceRemainingSec > 0f)
                return;

            HandleServerDataLoss(srv.ReferenceId, srv.HostDisplayName, MsrStorageDataLossCause.StorageHostDismantled, 0xFF);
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

            ReadServerSlots(srv, arr, forceUnityRead: true);
            MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(arr, BayTierScratch, BayOccScratch, BayHealthyScratch);

            bool anyOccupied = false;
            for (int b = 0; b < 8; b++)
            {
                if (BayOccScratch[b]) { anyOccupied = true; break; }
            }

            bool pastGrace = MsrHypervisorContext.WorldLoadGraceRemainingSec <= 0f;
            bool liveLossAllowed = pastGrace &&
                                   srv.IsHostedRackOnline() &&
                                   MsrHypervisorContext.GetHostMaintenanceState(srv.ReferenceId) != MsrHostMaintenanceState.InMaintenance;

            if (arr.Mode == MsrRaidMode.Jbod)
            {
                // JBOD / Stripe live hot-pull: apply severe data-loss breach immediately on any live extent using this bay
                // (so 1-click hot-swap onto a live Stripe drive never bypasses data-loss consequences).
                if (liveLossAllowed)
                    HandleServerDataLoss(srv.ReferenceId, srv.HostDisplayName, MsrStorageDataLossCause.RecklessDrivePull, bit);
            }
            else if (arr.Health == MsrArrayHealth.Offline)
            {
                // Fault tolerance exceeded on a live RAIDZ / Mirrors VDEV: immediately punish & mark hosted extents lost
                // so inserting fresh blank SSDs within the same tick can never bypass breach/WAN Resync recovery.
                if (liveLossAllowed)
                    HandleServerDataLoss(srv.ReferenceId, srv.HostDisplayName, MsrStorageDataLossCause.RecklessDrivePull, 0xFF);

                // Once all 8 bays are physically empty, clear the dead VDEV geometry ONLY if no undrained live extents remain.
                // (If a player powered off / entered Maint without draining and stripped all 8 SSDs, keeping Offline ensures
                // wrenching the chassis triggers StorageHostDismantled breach and re-inserting blank SSDs cannot bypass loss!)
                if (pastGrace && !anyOccupied && !HasLiveUndrainedContractExtents(srv.ReferenceId))
                {
                    ResetDeadVdevMetadataToEmpty(arr);
                    MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(arr, BayTierScratch, BayOccScratch, BayHealthyScratch);
                    MsrHypervisorContext.StateRevision++;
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
