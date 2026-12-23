using System;
using System.Collections.Generic;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Per-tick volume reconciliation for contracts, migrations, and R&amp;D scratch volumes plus live SAN I/O attribution.
    /// </summary>
    internal static class MsrStorageVolumeReconciler
    {
        private static readonly float[] _rwFreePhysScratch = new float[MsrStoragePlacementMath.MaxPoolStripeWidth];
        private static readonly float[] _rwEffIoScratch    = new float[MsrStoragePlacementMath.MaxPoolStripeWidth];
        private static readonly bool[]  _rwActiveScratch   = new bool[MsrStoragePlacementMath.MaxPoolStripeWidth];
        private static readonly float[] _rwWeightsScratch  = new float[MsrStoragePlacementMath.MaxPoolStripeWidth];
        private static readonly MsrStorageArrayState[] _rwArraysScratch = new MsrStorageArrayState[MsrStoragePlacementMath.MaxPoolStripeWidth];
        private static readonly Func<long, bool> _isFencedPredicate = MsrStorageVolumeScheduler.IsStorageFencedForMaintenance;
        /// <summary>
        /// Reconciles every contract LUN, MigrationDestExtent, and R&amp;D Lab RVOL across all network buckets,
        /// updates per-server AllocatedTb/LiveUsedTb/IsSanFull/IsSanHigh, and handles v0.9.0 auto-binding &amp;
        /// ephemeral R&amp;D scratch auto-recovery. Zero GC allocations in steady state.
        /// </summary>
        public static void ReconcileAllVolumes(
            List<MsrNetworkBucket> buckets,
            Dictionary<MsrNetworkBucket, List<MsrActiveContract>> contractsByBucket,
            float dt)
        {
            if (buckets == null) return;

            // Build volumes across all network buckets
            for (int b = 0; b < buckets.Count; b++)
            {
                MsrNetworkBucket net = buckets[b];
                if (net == null) continue;

                // 1. Reconcile contract extents & migration destination extents (reverse order so catastrophic VDEV breach removal is safe)
                if (contractsByBucket.TryGetValue(net, out var netContracts) && netContracts != null)
                {
                    for (int ci = netContracts.Count - 1; ci >= 0; ci--)
                    {
                        MsrActiveContract c = netContracts[ci];
                        if (c == null) continue;
                        if (c.Phase == MsrContractPhase.Completed || c.Phase == MsrContractPhase.Failed) continue;

                        float thinRatio = MsrHypervisorContext.GetGroupSanThinRatio(net.ScopeId, c.GroupName);
                        ReconcileContractExtents(c, net, thinRatio);
                        if (c.Phase == MsrContractPhase.Failed)
                        {
                            netContracts.RemoveAt(ci);
                            MsrHypervisorContext.ActiveContracts.Remove(c);
                            continue;
                        }

                        if (c.Phase == MsrContractPhase.Migrating && !string.IsNullOrEmpty(c.MigratingToGroup))
                        {
                            MsrNetworkBucket dstBucket = net;
                            if (c.MigratingToScopeId != 0L && c.MigratingToScopeId != net.ScopeId)
                            {
                                dstBucket = null;
                                for (int db = 0; db < buckets.Count; db++)
                                {
                                    if (buckets[db].ScopeId == c.MigratingToScopeId)
                                    {
                                        dstBucket = buckets[db];
                                        break;
                                    }
                                }
                            }
                            if (dstBucket != null)
                            {
                                float dstThin = MsrHypervisorContext.GetGroupSanThinRatio(dstBucket.ScopeId, c.MigratingToGroup);
                                ReconcileMigrationDestExtents(c, dstBucket, dstThin);
                            }
                        }
                    }
                }

                // 2. Reconcile R&D Lab volumes (RVOL) per ResearchLab group (clear immediately if switched to Production!)
                foreach (string grpName in net.AllGroupNames)
                {
                    bool isLabRole = MsrHypervisorContext.GetClusterRole(net.ScopeId, grpName) == MsrClusterRole.ResearchLab;
                    float rdUsedTb = isLabRole ? MsrResearchEngine.GetGroupRdStorageUsedTb(net.ScopeId, grpName) : 0f;
                    string scopedKey = MsrHypervisorContext.MakeScopedGroupKey(net.ScopeId, grpName);
                    if (string.IsNullOrEmpty(scopedKey)) continue;
                    ReconcileRdVolumes(net, grpName, scopedKey, rdUsedTb);
                }
            }

            // 2b. Stage 2 ZFS Replication: reserve 1.08x snapshot space on active Replica zpools BEFORE IsSanFull evaluation
            MsrStorageReplicationService.ReserveAllReplicaCapacity(buckets, contractsByBucket);

            // 3. Evaluate per-server IsSanFull / IsSanHigh hysteresis & Consolidated NVMe Standby (-50% Idle Watts)
            for (int b = 0; b < buckets.Count; b++)
            {
                MsrNetworkBucket net = buckets[b];
                if (net == null) continue;
                foreach (var kv in net.StorageByGroup)
                {
                    string grpName = kv.Key;
                    var slist = kv.Value;
                    if (slist == null) continue;
                    for (int i = 0; i < slist.Count; i++)
                    {
                        if (!(slist[i] is MsrStorageServer srv)) continue;
                        MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(srv.ReferenceId);
                        if (arr == null) continue;

                        bool wasFull = MsrHypervisorContext.SanFullArraysActive.Contains(arr.StorageRefId);
                        bool isFull = arr.UsableTb > 0.01f &&
                                      (arr.LiveUsedTb >= arr.UsableTb - 0.005f || (wasFull && arr.LiveUsedTb >= arr.UsableTb * 0.995f));
                        arr.IsSanFull = isFull;
                        arr.IsSanHigh = !isFull && arr.UsableTb > 0.01f &&
                                        arr.LiveUsedTb >= arr.UsableTb * MsrStorageArrayMath.ZfsCowOptimalCeilingFrac;
                        if (isFull) MsrHypervisorContext.SanFullArraysActive.Add(arr.StorageRefId);
                        else MsrHypervisorContext.SanFullArraysActive.Remove(arr.StorageRefId);

                        arr.IsNvmeStandby = false; // Pure OpenZFS dynamically stripes across all active VDEV shelves
                    }
                }
            }
        }

        private static void ReconcileContractExtents(MsrActiveContract c, MsrNetworkBucket net, float thinRatio)
        {
            if (c.TotalStorageTb <= 0.01f) return;

            // v0.9.0 save migration or freshly uninitialized contract: auto-bind cleanly with zero SLA dip
            if (c.VolumeExtents.Count == 0)
            {
                if (net.StorageByGroup.TryGetValue(c.GroupName, out var grpStorage) && grpStorage != null && grpStorage.Count > 0)
                {
                    MsrStorageVolumeScheduler.BindExtentsForGroup(
                        c.VolumeExtents,
                        grpStorage,
                        c.TotalStorageTb,
                        thinRatio,
                        c.TotalLiveStorageTb,
                        reserveImmediately: true,
                        preferredPath: c.Path,
                        scopeId: net.ScopeId,
                        groupName: c.GroupName,
                        preferredPoolName: c.PreferredStoragePool,
                        estIoGbps: Math.Max(0.25f, c.TotalStorageIoGbps),
                        placementSeed: c.ContractId);
                }
                return;
            }

            // Validate reachability, permanent loss, live spillover across sibling servers, and reserve capacity
            float totalAlloc = c.TotalStorageTb;
            float totalLive = c.TotalLiveStorageTb;
            float effThin = MsrHypervisorContext.NormalizeSanThinRatio(thinRatio);
            bool skipGraceLoss = MsrHypervisorContext.WorldLoadGraceRemainingSec > 0f;
            bool anyUnreachable = false;
            bool anyNeedsResync = false;
            bool anyMoving = false;
            bool anyArrayOverflow = false;
            long newlyFaultedStorageRefId = 0L;

            for (int i = 0; i < c.VolumeExtents.Count; i++)
            {
                MsrVolumeExtent ext = c.VolumeExtents[i];
                if (ext.IsMoving) anyMoving = true;

                // Stage 3 Multi-Host HA: same-tick 0.0 s SyncHealthy replica promotion + missing peer bind + replica reservations
                float preExtAlloc = totalAlloc * ext.ShareWeight;
                float preExtLive = totalLive * ext.ShareWeight;
                MsrStorageHaHealService.ReconcileExtentHaState(
                    ext, net, c.GroupName, preExtAlloc, preExtLive, effThin, isInitialBind: false,
                    out bool isHaPool, out bool haHasSyncHealthyCopy);
                if (isHaPool && !haHasSyncHealthyCopy)
                {
                    // Distinguish transient power/stale-rejoin pause on a CLEAN copy (keep waiting) from TOTAL permanent loss
                    // of every clean copy (so a stale/dirty online replica can never deadlock an extent forever).
                    bool anyTransientCopy = !skipGraceLoss &&
                        ((ext.PrimaryDirtyGb <= MsrStorageHaMirrorMath.SyncDirtyEpsilonGb &&
                          IsCopySlotTransientlyRecoverable(net, c.GroupName, ext.StorageRefId, ext.BayMask)) ||
                         (ext.Replica1StorageRefId != 0L && ext.Replica1DirtyGb <= MsrStorageHaMirrorMath.SyncDirtyEpsilonGb &&
                          IsCopySlotTransientlyRecoverable(net, c.GroupName, ext.Replica1StorageRefId, ext.Replica1BayMask)) ||
                         (ext.Replica2StorageRefId != 0L && ext.Replica2DirtyGb <= MsrStorageHaMirrorMath.SyncDirtyEpsilonGb &&
                          IsCopySlotTransientlyRecoverable(net, c.GroupName, ext.Replica2StorageRefId, ext.Replica2BayMask)));
                    if (skipGraceLoss || anyTransientCopy)
                    {
                        anyUnreachable = true;
                        continue;
                    }
                    // Every assigned copy is permanently faulted/missing -> fall through to mark NeedsResync & trigger Stage 2/breach!
                }

                if (!MsrStorageVolumeScheduler.IsStorageReachableInGroup(net, c.GroupName, ext.StorageRefId, out MsrStorageArrayState arr))
                {
                    // Legacy-save / orphan safety net: if this StorageRefId no longer exists anywhere in the world
                    // after world-load grace, mark NeedsResync so the contract can recover via WAN Resync instead of
                    // hanging forever in SAN Offline. Transient outages (powered-off rack, thermal halt, cut cable,
                    // or group mismatch) STILL exist in StorageServerByRefId and NEVER mark NeedsResync!
                    if (!skipGraceLoss && !ext.NeedsResync && !MsrHypervisorContext.StorageServerByRefId.ContainsKey(ext.StorageRefId))
                    {
                        ext.NeedsResync = true;
                        ext.MovingToStorageRefId = 0L;
                        ext.MovingToBayMask = 0;
                        ext.MoveDoneGb = 0f;
                        ext.MoveTotalGb = 0f;
                        ext.LastMoveRateGBps = 0f;
                        anyNeedsResync = true;
                        MsrHypervisorContext.StateRevision++;
                        continue;
                    }
                    anyUnreachable = true;
                    continue;
                }

                // Sanitize legacy 0xFF BayMask on <8-bay JBOD servers during world-load grace so empty bays never false-trip NeedsResync
                byte activeJbodMask = arr.Mode == MsrRaidMode.Jbod ? MsrStorageTopologyMath.GetActiveMemberBayMask(arr) : (byte)0xFF;
                bool isQuiescedMaint = MsrStorageVolumeScheduler.IsStorageQuiescedInMaintenance(ext.StorageRefId);
                if (isQuiescedMaint && arr.Mode == MsrRaidMode.Jbod && activeJbodMask != 0 && (ext.BayMask & activeJbodMask) == 0)
                {
                    // Rebind quiesced JBOD extent onto newly installed healthy SSDs during Maintenance Mode swap
                    ext.BayMask = MsrStorageVolumeScheduler.SelectJbodBayMask(arr, Math.Max(0.1f, totalAlloc * ext.ShareWeight), effThin);
                }
                else if (skipGraceLoss && arr.Mode == MsrRaidMode.Jbod && activeJbodMask != 0 && (ext.BayMask & activeJbodMask) != 0)
                {
                    ext.BayMask &= activeJbodMask;
                }

                if (!skipGraceLoss && !isQuiescedMaint && !ext.NeedsResync)
                {
                    bool newlyLost = false;
                    if (arr.Mode != MsrRaidMode.Jbod && arr.Health == MsrArrayHealth.Offline)
                    {
                        newlyLost = true;
                    }
                    else if (arr.Mode == MsrRaidMode.Jbod)
                    {
                        if ((ext.BayMask & activeJbodMask) == 0)
                        {
                            newlyLost = true;
                        }
                        else
                        {
                            for (int b = 0; b < 8; b++)
                            {
                                if ((ext.BayMask & (1 << b)) == 0) continue;
                                MsrBayRole role = arr.BayRoles[b];
                                if (role == MsrBayRole.Failed || role == MsrBayRole.Empty)
                                {
                                    newlyLost = true;
                                    break;
                                }
                            }
                        }
                    }

                    if (newlyLost)
                    {
                        ext.NeedsResync = true;
                        ext.MovingToStorageRefId = 0L;
                        ext.MovingToBayMask = 0;
                        ext.MoveDoneGb = 0f;
                        ext.MoveTotalGb = 0f;
                        ext.LastMoveRateGBps = 0f;
                        if (newlyFaultedStorageRefId == 0L)
                            newlyFaultedStorageRefId = ext.StorageRefId;
                        MsrHypervisorContext.StateRevision++;
                    }
                }

                if (ext.NeedsResync)
                {
                    anyNeedsResync = true;
                    continue;
                }

                float extLive = totalLive * ext.ShareWeight;
                float freePhys = Math.Max(0f, arr.UsableTb - arr.LiveUsedTb);
                if (totalLive > 0.01f && extLive > freePhys - 0.02f)
                    anyArrayOverflow = true;
            }

            // Apply severe VDEV data-loss breach penalty once per contract if passive SMART wear / offline VDEV newly destroyed live data
            if (newlyFaultedStorageRefId != 0L)
            {
                string faultHostName = MsrHypervisorContext.StorageServerByRefId.TryGetValue(newlyFaultedStorageRefId, out MsrStorageServer fsrv) && fsrv != null
                    ? fsrv.HostDisplayName
                    : $"Storage #{newlyFaultedStorageRefId}";
                // Stage 2 ZFS Replication Interception: protect contract in AwaitingReplicaFailover if Replica holds a valid snapshot
                if (!MsrStorageReplicationService.TryInterceptContractDataLoss(
                        c, net.ScopeId, newlyFaultedStorageRefId, MsrStorageDataLossCause.VdevFaultInPlace, faultHostName))
                {
                    MsrContractBillingService.ApplyStorageDataLossPenalty(
                        c, MsrStorageDataLossCause.VdevFaultInPlace, faultHostName, out bool contractFailed, out _, out _);
                    MsrHypervisorContext.RequestImmediateNetworkSync();
                    if (contractFailed)
                        return;
                }
            }

            // Live Contract Scale-Up / Autonomous Dedicated Spillover onto healthy sibling Storage Servers when current server physically fills up
            if (anyArrayOverflow && !anyNeedsResync && !anyMoving && !anyUnreachable &&
                net.StorageByGroup.TryGetValue(c.GroupName, out var spillStorage) && spillStorage != null && spillStorage.Count > 1)
            {
                string wantSpillPool = !string.IsNullOrWhiteSpace(c.PreferredStoragePool)
                    ? MsrStorageVolumeScheduler.NormalizePoolKey(c.PreferredStoragePool)
                    : null;
                if (wantSpillPool == null && c.VolumeExtents.Count > 0)
                {
                    // Keep Auto-zpool spillover strictly inside its current zpool so extents never cross redundancy modes
                    // or accidentally spill onto a Stage 2 Backup/Replica target zpool!
                    MsrStorageArrayState ownerArr = MsrHypervisorContext.GetStorageArrayState(c.VolumeExtents[0].StorageRefId);
                    if (ownerArr != null)
                        wantSpillPool = MsrStorageVolumeScheduler.NormalizePoolKey(ownerArr.PoolName);
                }
                MsrStorageVolumeScheduler.CandidateArraysScratch.Clear();
                for (int i = 0; i < spillStorage.Count; i++)
                {
                    if (!(spillStorage[i] is MsrStorageServer srv) || srv.IsBeingDestroyed) continue;
                    if (MsrStorageVolumeScheduler.IsStorageFencedForMaintenance(srv.ReferenceId)) continue;
                    MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(srv.ReferenceId);
                    if (arr == null || !arr.IsOnlineThisTick) continue;
                    string candPool = MsrStorageVolumeScheduler.NormalizePoolKey(arr.PoolName);
                    if (wantSpillPool != null)
                    {
                        if (!string.Equals(candPool, wantSpillPool, StringComparison.OrdinalIgnoreCase)) continue;
                    }
                    else if (MsrHypervisorContext.IsPoolReplicaTarget(net.ScopeId, c.GroupName, candPool))
                    {
                        continue;
                    }
                    MsrStorageVolumeScheduler.CandidateArraysScratch.Add(arr);
                }

                if (MsrStorageVolumeScheduler.CandidateArraysScratch.Count > 1 &&
                    MsrStoragePlacementMath.SpilloverContractExtentsIfNeeded(
                        c.VolumeExtents, MsrStorageVolumeScheduler.CandidateArraysScratch, totalAlloc, totalLive, effThin, c.Path))
                {
                    MsrHypervisorContext.StateRevision++;
                }
            }

            for (int i = 0; i < c.VolumeExtents.Count; i++)
            {
                MsrVolumeExtent ext = c.VolumeExtents[i];
                if (ext.NeedsResync) continue;
                if (!MsrStorageVolumeScheduler.IsStorageReachableInGroup(net, c.GroupName, ext.StorageRefId, out MsrStorageArrayState arr))
                    continue;

                float extAlloc = totalAlloc * ext.ShareWeight;
                float extLive = totalLive * ext.ShareWeight;

                // Live Scale-Up JBOD BayMask widening when contract grew beyond current bays' virtual OR physical capacity
                if (arr.Mode == MsrRaidMode.Jbod && !ext.IsMoving)
                {
                    float maskCapPhys = MsrStorageVolumeScheduler.GetJbodMaskCapacityTb(arr, ext.BayMask);
                    float maskCapVirt = maskCapPhys * effThin;
                    if (extAlloc > maskCapVirt + 0.05f || extLive > maskCapPhys - 0.02f)
                    {
                        float deficitVirt = Math.Max(0f, extAlloc - maskCapVirt);
                        float deficitPhys = Math.Max(0f, extLive - (maskCapPhys - 0.05f));
                        for (int b = 0; b < 8 && (deficitVirt > 0.01f || deficitPhys > 0.01f); b++)
                        {
                            if ((ext.BayMask & (1 << b)) != 0) continue;
                            if (!MsrStorageArrayMath.IsActiveMemberRole(arr.BayRoles[b])) continue;
                            float freeBayVirt = MsrStorageVolumeScheduler.GetJbodBayFreeVirtualTb(arr, b, effThin);
                            float freeBayPhys = Math.Max(0f, MsrStorageArrayMath.GetDriveCapacityTb(arr.LastBayTier[b]) - arr.JbodBayLiveUsedTb[b]);
                            if (freeBayVirt > 0.05f && freeBayPhys > 0.05f)
                            {
                                ext.BayMask |= (byte)(1 << b);
                                deficitVirt = Math.Max(0f, deficitVirt - freeBayVirt);
                                deficitPhys = Math.Max(0f, deficitPhys - freeBayPhys);
                            }
                        }
                    }
                }
                else if (arr.Mode != MsrRaidMode.Jbod && !ext.IsMoving)
                {
                    ext.BayMask = 0xFF;
                }

                MsrStorageVolumeScheduler.ReserveExtentCapacity(arr, ext.BayMask, extAlloc, extLive, ext.IsMoving);

                // Reserve in-flight Storage vMotion / ZVOL move destination capacity & HasMovingVolume so concurrent placements/DRS cannot overpack destination
                if (ext.IsMoving)
                {
                    if (ext.IsIntraServerBayMove && arr.Mode == MsrRaidMode.Jbod)
                    {
                        byte addMask = (byte)(ext.MovingToBayMask & ~ext.BayMask);
                        if (addMask != 0)
                        {
                            float addCap = MsrStorageVolumeScheduler.GetJbodMaskCapacityTb(arr, addMask);
                            if (addCap > 0.001f)
                            {
                                for (int b = 0; b < 8; b++)
                                {
                                    if ((addMask & (1 << b)) == 0 || !MsrStorageArrayMath.IsActiveMemberRole(arr.BayRoles[b])) continue;
                                    float frac = MsrStorageArrayMath.GetDriveCapacityTb(arr.LastBayTier[b]) / addCap;
                                    arr.JbodBayAllocatedTb[b] += extAlloc * frac;
                                    arr.JbodBayLiveUsedTb[b] += extLive * frac;
                                }
                            }
                        }
                    }
                    else if (!ext.IsIntraServerBayMove &&
                             MsrStorageVolumeScheduler.IsStorageReachableInGroup(net, c.GroupName, ext.MovingToStorageRefId, out MsrStorageArrayState moveDstArr))
                    {
                        MsrStorageVolumeScheduler.ReserveIncomingMoveCapacity(moveDstArr, ext.MovingToBayMask, extAlloc, extLive, ext.MoveFraction);
                    }
                }
            }
        }

        private static void ReconcileMigrationDestExtents(MsrActiveContract c, MsrNetworkBucket dstNet, float dstThin)
        {
            if (c.MigrationDestExtents.Count == 0)
            {
                if (dstNet.StorageByGroup.TryGetValue(c.MigratingToGroup, out var dstStorage) && dstStorage != null && dstStorage.Count > 0)
                {
                    MsrStorageVolumeScheduler.BindExtentsForGroup(
                        c.MigrationDestExtents,
                        dstStorage,
                        Math.Max(0.1f, c.TotalStorageTb),
                        dstThin,
                        liveTb: Math.Max(0.1f, c.TotalLiveStorageTb),
                        reserveImmediately: false,
                        preferredPath: c.Path,
                        scopeId: dstNet.ScopeId,
                        groupName: c.MigratingToGroup,
                        preferredPoolName: c.MigratingToPool,
                        estIoGbps: Math.Max(0.25f, c.TotalStorageIoGbps),
                        placementSeed: c.ContractId);
                }
                if (c.MigrationDestExtents.Count == 0)
                    return;
            }

            float totalAlloc = c.TotalStorageTb;
            float totalLive = c.TotalLiveStorageTb * c.MigrationFraction;
            float dstEffThin = MsrHypervisorContext.NormalizeSanThinRatio(dstThin);
            for (int i = 0; i < c.MigrationDestExtents.Count; i++)
            {
                MsrVolumeExtent ext = c.MigrationDestExtents[i];
                float extAlloc = totalAlloc * ext.ShareWeight;
                float extLive = totalLive * ext.ShareWeight;
                MsrStorageHaHealService.ReconcileExtentHaState(
                    ext, dstNet, c.MigratingToGroup, extAlloc, extLive, dstEffThin, isInitialBind: c.MigrationDoneGb <= 0.01f,
                    out _, out _);
                if (!MsrStorageVolumeScheduler.IsStorageReachableInGroup(dstNet, c.MigratingToGroup, ext.StorageRefId, out MsrStorageArrayState arr))
                    continue;
                MsrStorageVolumeScheduler.ReserveExtentCapacity(arr, ext.BayMask, extAlloc, extLive, isMoving: true);
            }
        }

        private static bool IsCopySlotTransientlyRecoverable(
            MsrNetworkBucket net, string grpName, long storageRefId, byte bayMask)
        {
            if (storageRefId == 0L) return false;
            if (!MsrStorageVolumeScheduler.IsStorageReachableInGroup(net, grpName, storageRefId, out MsrStorageArrayState arr))
            {
                // Transiently powered off / thermal halt / cut cable / wrong group if server still exists in world!
                return MsrHypervisorContext.StorageServerByRefId.ContainsKey(storageRefId);
            }
            if (MsrStorageVolumeScheduler.IsStorageQuiescedInMaintenance(storageRefId))
                return true;
            if (arr.Mode != MsrRaidMode.Jbod)
                return arr.Health != MsrArrayHealth.Offline && arr.Health != MsrArrayHealth.Empty;

            byte activeMask = MsrStorageTopologyMath.GetActiveMemberBayMask(arr);
            if (activeMask == 0 || (bayMask & activeMask) == 0) return false;
            for (int b = 0; b < 8; b++)
            {
                if ((bayMask & (1 << b)) == 0) continue;
                MsrBayRole role = arr.BayRoles[b];
                if (role == MsrBayRole.Failed || role == MsrBayRole.Empty) return false;
            }
            return true;
        }

        private static void ReconcileRdVolumes(MsrNetworkBucket net, string grpName, string scopedKey, float rdUsedTb)
        {
            MsrHypervisorContext.RdVolumeExtentsByGroup.TryGetValue(scopedKey, out List<MsrVolumeExtent> extents);
            if (rdUsedTb <= 0.01f)
            {
                if (extents != null && extents.Count > 0)
                    extents.Clear();
                if (MsrHypervisorContext.RdEvacuatedStorageRefIds.Count > 0 &&
                    net.StorageByGroup.TryGetValue(grpName, out var clearList) && clearList != null)
                {
                    for (int i = 0; i < clearList.Count; i++)
                    {
                        if (clearList[i] != null)
                            MsrHypervisorContext.RdEvacuatedStorageRefIds.Remove(clearList[i].HostRefId);
                    }
                }
                return;
            }

            if (extents == null)
            {
                extents = new List<MsrVolumeExtent>(4);
                MsrHypervisorContext.RdVolumeExtentsByGroup[scopedKey] = extents;
            }

            bool skipGraceLoss = MsrHypervisorContext.WorldLoadGraceRemainingSec > 0f;
            float lostWeight = 0f;
            bool anyMoving = false;
            bool anyTransientUnreachable = false;

            for (int i = extents.Count - 1; i >= 0; i--)
            {
                MsrVolumeExtent ext = extents[i];

                // Stage 3 Multi-Host HA for R&D Lab volumes: promote SyncHealthy peer, bind replicas & reserve replica capacity
                float preRdTb = rdUsedTb * ext.ShareWeight;
                MsrStorageHaHealService.ReconcileExtentHaState(
                    ext, net, grpName, preRdTb, preRdTb, 1.0f, isInitialBind: false,
                    out bool rdIsHa, out bool rdHasSyncHealthy);
                if (rdIsHa && !rdHasSyncHealthy)
                {
                    bool anyTransient = skipGraceLoss ||
                        (ext.PrimaryDirtyGb <= MsrStorageHaMirrorMath.SyncDirtyEpsilonGb &&
                         IsCopySlotTransientlyRecoverable(net, grpName, ext.StorageRefId, ext.BayMask)) ||
                        (ext.Replica1StorageRefId != 0L && ext.Replica1DirtyGb <= MsrStorageHaMirrorMath.SyncDirtyEpsilonGb &&
                         IsCopySlotTransientlyRecoverable(net, grpName, ext.Replica1StorageRefId, ext.Replica1BayMask)) ||
                        (ext.Replica2StorageRefId != 0L && ext.Replica2DirtyGb <= MsrStorageHaMirrorMath.SyncDirtyEpsilonGb &&
                         IsCopySlotTransientlyRecoverable(net, grpName, ext.Replica2StorageRefId, ext.Replica2BayMask));
                    if (anyTransient)
                    {
                        anyTransientUnreachable = true;
                        continue;
                    }
                    lostWeight += ext.ShareWeight;
                    extents.RemoveAt(i);
                    continue;
                }

                if (!MsrStorageVolumeScheduler.IsStorageReachableInGroup(net, grpName, ext.StorageRefId, out MsrStorageArrayState arr))
                {
                    // Distinguish transiently powered-off rack in this group from permanently destroyed/reassigned storage server
                    bool stillOwnedByGroup = false;
                    if (MsrHypervisorContext.StorageServerByRefId.TryGetValue(ext.StorageRefId, out MsrStorageServer liveSrv) &&
                        liveSrv != null && !liveSrv.IsBeingDestroyed &&
                        string.Equals(MsrServerGroups.SanitizeGroupName(liveSrv.GroupName), grpName, StringComparison.OrdinalIgnoreCase))
                    {
                        stillOwnedByGroup = true;
                    }
                    if (!stillOwnedByGroup && !skipGraceLoss)
                    {
                        lostWeight += ext.ShareWeight;
                        extents.RemoveAt(i);
                        continue;
                    }
                    anyTransientUnreachable = true;
                    continue;
                }

                if (ext.IsMoving)
                    anyMoving = true;

                // Sanitize legacy 0xFF BayMask on <8-bay JBOD servers during world-load grace so empty bays never false-trip loss
                byte activeJbodMask = arr.Mode == MsrRaidMode.Jbod ? MsrStorageTopologyMath.GetActiveMemberBayMask(arr) : (byte)0xFF;
                bool isQuiescedMaint = MsrStorageVolumeScheduler.IsStorageQuiescedInMaintenance(ext.StorageRefId);
                if (isQuiescedMaint && arr.Mode == MsrRaidMode.Jbod && activeJbodMask != 0 && (ext.BayMask & activeJbodMask) == 0)
                {
                    ext.BayMask = MsrStorageTopologyMath.WidenJbodBayMaskForRd(arr, 0, Math.Max(0.5f, rdUsedTb * ext.ShareWeight), 0f);
                }
                else if (skipGraceLoss && arr.Mode == MsrRaidMode.Jbod && activeJbodMask != 0 && (ext.BayMask & activeJbodMask) != 0)
                {
                    ext.BayMask &= activeJbodMask;
                }

                bool lost = !isQuiescedMaint && ext.NeedsResync;
                if (!lost && !skipGraceLoss && !isQuiescedMaint)
                {
                    if (arr.Mode != MsrRaidMode.Jbod && arr.Health == MsrArrayHealth.Offline)
                        lost = true;
                    else if (arr.Mode == MsrRaidMode.Jbod)
                    {
                        if ((ext.BayMask & activeJbodMask) == 0)
                        {
                            lost = true;
                        }
                        else
                        {
                            for (int b = 0; b < 8; b++)
                            {
                                if ((ext.BayMask & (1 << b)) == 0) continue;
                                MsrBayRole role = arr.BayRoles[b];
                                if (role == MsrBayRole.Failed || role == MsrBayRole.Empty)
                                {
                                    lost = true;
                                    break;
                                }
                            }
                        }
                    }
                }

                if (lost)
                {
                    lostWeight += ext.ShareWeight;
                    extents.RemoveAt(i);
                }
            }

            // Ephemeral R&D scratch auto-recovery: rollback up to 10% phase progress & re-read exact surviving group scratch TB!
            if (lostWeight > 0.001f)
            {
                MsrResearchEngine.OnRdScratchVolumeLost(scopedKey, Math.Min(1f, lostWeight));
                rdUsedTb = MsrResearchEngine.GetGroupRdStorageUsedTb(net.ScopeId, grpName);
                if (rdUsedTb <= 0.01f)
                {
                    extents.Clear();
                    return;
                }
                MsrStorageVolumeScheduler.NormalizeShareWeights(extents);
            }

            // Live multi-server scale-out, proportional capacity rebalancing, and JBOD bay widening (zero-GC)
            if (extents.Count == 0 || (!anyMoving && !anyTransientUnreachable))
            {
                MsrStorageVolumeScheduler.CandidateArraysScratch.Clear();
                if (net.StorageByGroup.TryGetValue(grpName, out var grpStorage) && grpStorage != null)
                {
                    for (int i = 0; i < grpStorage.Count; i++)
                    {
                        if (!(grpStorage[i] is MsrStorageServer srv) || srv.IsBeingDestroyed) continue;
                        if (MsrStorageVolumeScheduler.IsStorageFencedForMaintenance(srv.ReferenceId))
                        {
                            MsrHypervisorContext.RdEvacuatedStorageRefIds.Add(srv.ReferenceId);
                            continue;
                        }
                        MsrStorageArrayState arr = MsrHypervisorContext.GetOrCreateStorageArray(srv.ReferenceId);
                        if (arr != null && arr.IsOnlineThisTick)
                            MsrStorageVolumeScheduler.CandidateArraysScratch.Add(arr);
                    }
                }

                if (MsrStorageVolumeScheduler.CandidateArraysScratch.Count > 0)
                {
                    string rdPrefPool = MsrHypervisorContext.GetGroupRdStoragePool(net.ScopeId, grpName);
                    if (!string.IsNullOrEmpty(rdPrefPool))
                    {
                        string wantRdKey = MsrStorageVolumeScheduler.NormalizePoolKey(rdPrefPool);
                        MsrStorageVolumeScheduler.PoolArraysScratch.Clear();
                        for (int i = 0; i < MsrStorageVolumeScheduler.CandidateArraysScratch.Count; i++)
                        {
                            MsrStorageArrayState cand = MsrStorageVolumeScheduler.CandidateArraysScratch[i];
                            if (cand != null && cand.Health != MsrArrayHealth.Offline && cand.Health != MsrArrayHealth.Empty &&
                                cand.UsableTb > 0.01f &&
                                string.Equals(MsrStorageVolumeScheduler.NormalizePoolKey(cand.PoolName), wantRdKey, StringComparison.OrdinalIgnoreCase))
                            {
                                MsrStorageVolumeScheduler.PoolArraysScratch.Add(cand);
                            }
                        }
                        if (MsrStorageVolumeScheduler.PoolArraysScratch.Count > 0)
                        {
                            MsrStorageVolumeScheduler.CandidateArraysScratch.Clear();
                            for (int i = 0; i < MsrStorageVolumeScheduler.PoolArraysScratch.Count; i++)
                                MsrStorageVolumeScheduler.CandidateArraysScratch.Add(MsrStorageVolumeScheduler.PoolArraysScratch[i]);
                        }
                    }

                    float desiredIoGbps = MsrHypervisorContext.GetLastTickRdIoGbps(scopedKey);
                    string labPoolKey = MsrStorageVolumeScheduler.CandidateArraysScratch[0].PoolName;
                    for (int i = 1; i < MsrStorageVolumeScheduler.CandidateArraysScratch.Count; i++)
                    {
                        if (!string.Equals(MsrStorageVolumeScheduler.NormalizePoolKey(MsrStorageVolumeScheduler.CandidateArraysScratch[i].PoolName), MsrStorageVolumeScheduler.NormalizePoolKey(labPoolKey), StringComparison.OrdinalIgnoreCase))
                        {
                            labPoolKey = string.Empty;
                            break;
                        }
                    }
                    MsrPlacementPolicy labPoolPolicy = MsrHypervisorContext.GetStoragePoolPolicy(net.ScopeId, grpName, labPoolKey);
                    MsrStoragePlacementMath.ReconcileRdExtentDistribution(
                        extents,
                        MsrStorageVolumeScheduler.CandidateArraysScratch,
                        MsrHypervisorContext.RdEvacuatedStorageRefIds,
                        rdUsedTb,
                        desiredIoGbps,
                        labPoolPolicy);
                }
            }

            for (int i = 0; i < extents.Count; i++)
            {
                MsrVolumeExtent ext = extents[i];
                if (!MsrStorageVolumeScheduler.IsStorageReachableInGroup(net, grpName, ext.StorageRefId, out MsrStorageArrayState arr))
                    continue;
                float extTb = rdUsedTb * ext.ShareWeight;
                MsrStorageVolumeScheduler.ReserveExtentCapacity(arr, ext.BayMask, extTb, extTb, ext.IsMoving);
                if (ext.IsMoving && !ext.IsIntraServerBayMove &&
                    MsrStorageVolumeScheduler.IsStorageReachableInGroup(net, grpName, ext.MovingToStorageRefId, out MsrStorageArrayState moveDstArr))
                {
                    MsrStorageVolumeScheduler.ReserveIncomingMoveCapacity(moveDstArr, ext.MovingToBayMask, extTb, extTb, ext.MoveFraction);
                }
            }
        }

        public static void ComputeExtentListSanState(
            List<MsrVolumeExtent> extents,
            MsrNetworkBucket net,
            string expectedGroup,
            out bool anyNeedsResync,
            out bool anyOfflineUnreachable,
            out bool anySanFull,
            out bool anySanHigh,
            out float worstSanDelayMs,
            out float effectiveSanIoCapGBps)
        {
            anyNeedsResync = false;
            anyOfflineUnreachable = false;
            anySanFull = false;
            anySanHigh = false;
            worstSanDelayMs = 0f;
            effectiveSanIoCapGBps = 0f;

            if (extents == null || extents.Count == 0)
            {
                anyOfflineUnreachable = true;
                return;
            }

            float minWeightedCap = float.MaxValue;
            int reachableCount = 0;

            for (int i = 0; i < extents.Count; i++)
            {
                MsrVolumeExtent ext = extents[i];
                if (ext.NeedsResync)
                {
                    anyNeedsResync = true;
                    continue;
                }

                // Stage 3 Stale-Copy Guard: a Primary with PrimaryDirtyGb > 0 is catching up and MUST NOT serve reads/writes
                if (ext.PrimaryDirtyGb > MsrStorageHaMirrorMath.SyncDirtyEpsilonGb)
                {
                    anyOfflineUnreachable = true;
                    continue;
                }

                if (!MsrStorageVolumeScheduler.IsStorageReachableInGroup(net, expectedGroup, ext.StorageRefId, out MsrStorageArrayState arr))
                {
                    anyOfflineUnreachable = true;
                    continue;
                }

                if (arr.Health == MsrArrayHealth.Offline || arr.EffectiveIoGbps <= 0.001f)
                {
                    anyOfflineUnreachable = true;
                    continue;
                }

                reachableCount++;
                if (arr.IsSanFull) anySanFull = true;
                if (arr.IsSanHigh) anySanHigh = true;
                float totalDelay = arr.ArraySanIoDelayMs + arr.SanReplicationDelayMs;
                if (totalDelay > worstSanDelayMs) worstSanDelayMs = totalDelay;

                float availIo = MsrStoragePlacementMath.ComputeExtentWeightedIoCeiling(arr.EffectiveIoGbps, ext.ShareWeight);
                if (availIo < minWeightedCap) minWeightedCap = availIo;
            }

            if (reachableCount > 0 && minWeightedCap < float.MaxValue)
                effectiveSanIoCapGBps = minWeightedCap;
        }

        /// <summary>
        /// Step 2b (right after ReconcileAllVolumes): advances byte-conserving, knee-safe OpenZFS TXG commit flushes
        /// on every online VDEV so ActiveTxgFlushGBps is already accounted inside LiveWriteIoGbps &amp; LiveIoGbps
        /// for Pass 1D (ArraySanIoDelayMs), Pass C (R&amp;D), Pass D scavengers, and Step D power/UI. Zero-GC.
        /// </summary>
        public static void StepAllVdevTxgFlushes(List<MsrNetworkBucket> buckets, float dt)
        {
            if (buckets == null || dt <= 0f) return;

            for (int b = 0; b < buckets.Count; b++)
            {
                MsrNetworkBucket net = buckets[b];
                if (net == null) continue;
                foreach (var kv in net.StorageByGroup)
                {
                    var slist = kv.Value;
                    if (slist == null) continue;
                    for (int i = 0; i < slist.Count; i++)
                    {
                        if (!(slist[i] is MsrStorageServer srv) || srv.IsBeingDestroyed) continue;
                        MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(srv.ReferenceId);
                        if (arr == null || !arr.IsOnlineThisTick || arr.Health == MsrArrayHealth.Offline || arr.EffectiveIoGbps <= 0.01f)
                            continue;

                        MsrStoragePlacementMath.StepSingleVdevTxgFlush(arr, dt);
                    }
                }
            }
        }

        /// <summary>
        /// Computes OpenZFS headroom-bounded free-space write weights across a contract's reachable extents. Zero-GC.
        /// </summary>
        internal static int ComputeContractWriteWeightsForExtents(
            MsrActiveContract c,
            MsrNetworkBucket net,
            float[] dstWeights,
            MsrStorageArrayState[] dstArrays = null)
        {
            if (c == null || net == null || c.VolumeExtents == null || c.VolumeExtents.Count == 0 || dstWeights == null)
                return 0;

            int count = Math.Min(c.VolumeExtents.Count, Math.Min(dstWeights.Length, MsrStoragePlacementMath.MaxPoolStripeWidth));
            for (int i = 0; i < count; i++)
            {
                MsrVolumeExtent ext = c.VolumeExtents[i];
                if (!ext.NeedsResync &&
                    MsrStorageVolumeScheduler.IsStorageReachableInGroup(net, c.GroupName, ext.StorageRefId, out MsrStorageArrayState arr) &&
                    arr.Health != MsrArrayHealth.Offline && arr.Health != MsrArrayHealth.Empty && arr.UsableTb > 0.01f)
                {
                    _rwActiveScratch[i] = true;
                    _rwFreePhysScratch[i] = Math.Max(0.05f, arr.UsableTb - (arr.LiveUsedTb + arr.PendingIncomingLiveTb));
                    _rwEffIoScratch[i] = Math.Max(0.5f, arr.EffectiveIoGbps);
                    if (dstArrays != null && i < dstArrays.Length) dstArrays[i] = arr;
                }
                else
                {
                    _rwActiveScratch[i] = false;
                    _rwFreePhysScratch[i] = 0f;
                    _rwEffIoScratch[i] = 0f;
                    if (dstArrays != null && i < dstArrays.Length) dstArrays[i] = null;
                }
            }

            return MsrStoragePlacementMath.ComputeHeadroomBoundedWriteWeights(
                _rwFreePhysScratch, _rwEffIoScratch, _rwActiveScratch, count, dstWeights, maxSingleWeight: 0.65f);
        }

        /// <summary>
        /// Routes split Read (by cold ShareWeight) and Write (by headroom-bounded free-space weight, 65% streaming + 35% TXG buffer)
        /// across a contract's extents so reads hit where blocks live while new writes flow onto free VDEVs. Zero-GC.
        /// </summary>
        public static void AddContractLiveReadWriteIoToExtents(
            MsrActiveContract c,
            MsrNetworkBucket net,
            float readGBps,
            float writeGBps,
            float dt)
        {
            if (c == null || net == null || c.VolumeExtents == null || c.VolumeExtents.Count == 0) return;
            if (readGBps <= 0.0001f && writeGBps <= 0.0001f) return;

            int count = Math.Min(c.VolumeExtents.Count, MsrStoragePlacementMath.MaxPoolStripeWidth);

            // 1. Reads follow historical block residency (ext.ShareWeight)
            if (readGBps > 0.0001f)
            {
                for (int i = 0; i < count; i++)
                {
                    MsrVolumeExtent ext = c.VolumeExtents[i];
                    if (ext.NeedsResync) continue;
                    if (MsrStorageVolumeScheduler.IsStorageReachableInGroup(net, c.GroupName, ext.StorageRefId, out MsrStorageArrayState arr))
                    {
                        float r = readGBps * ext.ShareWeight;
                        arr.LiveReadIoGbps += r;
                        arr.LiveIoGbps += r;
                    }
                }
            }

            // 2. Writes follow OpenZFS headroom-bounded free-space weights (65% immediate stream + 35% TXG dirty buffer)
            if (writeGBps > 0.0001f)
            {
                int active = ComputeContractWriteWeightsForExtents(c, net, _rwWeightsScratch, _rwArraysScratch);
                if (active > 0)
                {
                    float safeDt = dt > 0f ? dt : 0.5f;
                    for (int i = 0; i < count; i++)
                    {
                        MsrStorageArrayState arr = _rwArraysScratch[i];
                        float wWeight = _rwWeightsScratch[i];
                        if (arr == null || wWeight <= 0.00001f) continue;

                        float wShare = writeGBps * wWeight;
                        float immediateStream = wShare * 0.65f;
                        float txgDirtyGb = wShare * 0.35f * safeDt;
                        arr.LiveWriteIoGbps += immediateStream;
                        arr.LiveIoGbps += immediateStream;
                        arr.PendingTxgDirtyGb += txgDirtyGb;
                    }
                }
            }
        }

        /// <summary>
        /// Organic zero-churn OpenZFS empty-VDEV catch-up on newly written contract blocks (<paramref name="deltaLiveTb"/> &gt; 0):
        /// optionally appends an empty (&lt;10% full) unfenced healthy VDEV in the same zpool up to natural stripe width
        /// (with full JBOD BayMask &amp; Stage 3 HA RF=2/RF=3 safety and 0 fake heal storms), then updates ShareWeights
        /// strictly conserving cold blocks on existing VDEVs. Zero-GC in steady state.
        /// </summary>
        public static void TryApplyOrganicEmptyVdevGrowth(
            MsrActiveContract c,
            MsrNetworkBucket net,
            float oldTotalLiveTb,
            float deltaLiveTb,
            float effThin)
        {
            if (c == null || net == null || deltaLiveTb <= 0.0005f || c.VolumeExtents == null || c.VolumeExtents.Count == 0)
                return;

            // Skip while any extent is migrating or awaiting resync
            float sumBoundFill = 0f;
            int boundCount = 0;
            string poolKey = null;
            for (int i = 0; i < c.VolumeExtents.Count; i++)
            {
                MsrVolumeExtent ext = c.VolumeExtents[i];
                if (ext.IsMoving || ext.NeedsResync) return;
                if (!MsrStorageVolumeScheduler.IsStorageReachableInGroup(net, c.GroupName, ext.StorageRefId, out MsrStorageArrayState arr))
                    return;
                if (poolKey == null)
                    poolKey = MsrStorageVolumeScheduler.NormalizePoolKey(arr.PoolName);
                if (arr.UsableTb > 0.01f)
                {
                    sumBoundFill += arr.LiveUsedTb / arr.UsableTb;
                    boundCount++;
                }
            }
            if (boundCount == 0 || poolKey == null) return;

            float avgBoundFill = sumBoundFill / boundCount;

            // Check if an empty (<10% full) healthy unfenced VDEV exists in the same zpool while current extents exceed 25% fill
            if (avgBoundFill > 0.25f &&
                c.VolumeExtents.Count < MsrStoragePlacementMath.MaxPoolStripeWidth &&
                net.StorageByGroup.TryGetValue(c.GroupName, out var grpStorage) && grpStorage != null && grpStorage.Count > c.VolumeExtents.Count)
            {
                MsrStorageVolumeScheduler.PoolArraysScratch.Clear();
                float sumPoolIo = 0f;
                for (int i = 0; i < grpStorage.Count; i++)
                {
                    if (!(grpStorage[i] is MsrStorageServer srv) || srv.IsBeingDestroyed) continue;
                    if (MsrStorageVolumeScheduler.IsStorageFencedForMaintenance(srv.ReferenceId)) continue;
                    MsrStorageArrayState a = MsrHypervisorContext.GetStorageArrayState(srv.ReferenceId);
                    if (a == null || !a.IsOnlineThisTick || a.Health == MsrArrayHealth.Offline || a.Health == MsrArrayHealth.Empty || a.UsableTb <= 0.01f || a.IsSanFull)
                        continue;
                    if (!string.Equals(MsrStorageVolumeScheduler.NormalizePoolKey(a.PoolName), poolKey, StringComparison.OrdinalIgnoreCase))
                        continue;
                    MsrStorageVolumeScheduler.PoolArraysScratch.Add(a);
                    sumPoolIo += a.EffectiveIoGbps;
                }

                int poolCount = MsrStorageVolumeScheduler.PoolArraysScratch.Count;
                float avgPoolIo = poolCount > 0 ? (sumPoolIo / poolCount) : 8.0f;
                int naturalWidth = MsrStoragePlacementMath.ComputeNaturalStripeWidth(
                    c.TotalStorageTb, Math.Max(0.25f, c.TotalStorageIoGbps), poolCount, avgPoolIo);

                if (c.VolumeExtents.Count < naturalWidth)
                {
                    MsrStorageArrayState emptiest = null;
                    float lowestFill = 0.10f; // Must be < 10% full to qualify as a fresh/empty VDEV
                    for (int i = 0; i < poolCount; i++)
                    {
                        MsrStorageArrayState cand = MsrStorageVolumeScheduler.PoolArraysScratch[i];
                        if (cand.HasMovingVolume) continue;
                        float fill = (cand.LiveUsedTb + cand.PendingIncomingLiveTb) / Math.Max(0.01f, cand.UsableTb);
                        if (fill >= lowestFill) continue;

                        bool alreadyUsed = false;
                        for (int ei = 0; ei < c.VolumeExtents.Count; ei++)
                        {
                            MsrVolumeExtent ex = c.VolumeExtents[ei];
                            if (ex.StorageRefId == cand.StorageRefId ||
                                ex.Replica1StorageRefId == cand.StorageRefId ||
                                ex.Replica2StorageRefId == cand.StorageRefId)
                            {
                                alreadyUsed = true;
                                break;
                            }
                        }
                        if (alreadyUsed) continue;

                        lowestFill = fill;
                        emptiest = cand;
                    }

                    if (emptiest != null)
                    {
                        // JBOD safety: ensure valid active BayMask before appending
                        byte newBayMask = emptiest.Mode == MsrRaidMode.Jbod
                            ? MsrStorageVolumeScheduler.SelectJbodBayMask(emptiest, Math.Max(0.25f, deltaLiveTb), effThin)
                            : (byte)0xFF;

                        if (newBayMask != 0)
                        {
                            // Stage 3 Multi-Host HA safety: bind RF-1 distinct replica peers with DirtyGb = 0f (0 fake 20 GB heal storms!)
                            MsrStoragePoolRedundancyMode redMode = MsrHypervisorContext.GetStoragePoolRedundancyMode(net.ScopeId, c.GroupName, poolKey);
                            int rf = MsrStorageHaMirrorMath.GetReplicationFactor(redMode);
                            MsrStorageArrayState peer1 = null;
                            MsrStorageArrayState peer2 = null;
                            byte peer1Mask = 0xFF;
                            byte peer2Mask = 0xFF;
                            bool haReady = true;

                            if (rf >= 2)
                            {
                                peer1 = MsrStorageHaMirrorMath.PickBestReplicaPeer(
                                    MsrStorageVolumeScheduler.PoolArraysScratch, net.StorageFaultDomains,
                                    emptiest.StorageRefId, 0L, Math.Max(0.05f, deltaLiveTb), _isFencedPredicate, 0L);
                                if (peer1 == null) haReady = false;
                                else if (peer1.Mode == MsrRaidMode.Jbod)
                                {
                                    peer1Mask = MsrStorageVolumeScheduler.SelectJbodBayMask(peer1, Math.Max(0.25f, deltaLiveTb), effThin);
                                    if (peer1Mask == 0) haReady = false;
                                }
                            }
                            if (haReady && rf >= 3)
                            {
                                peer2 = MsrStorageHaMirrorMath.PickBestReplicaPeer(
                                    MsrStorageVolumeScheduler.PoolArraysScratch, net.StorageFaultDomains,
                                    emptiest.StorageRefId, peer1.StorageRefId, Math.Max(0.05f, deltaLiveTb), _isFencedPredicate, 0L);
                                if (peer2 == null) haReady = false;
                                else if (peer2.Mode == MsrRaidMode.Jbod)
                                {
                                    peer2Mask = MsrStorageVolumeScheduler.SelectJbodBayMask(peer2, Math.Max(0.25f, deltaLiveTb), effThin);
                                    if (peer2Mask == 0) haReady = false;
                                }
                            }

                            if (haReady)
                            {
                                c.VolumeExtents.Add(new MsrVolumeExtent
                                {
                                    StorageRefId = emptiest.StorageRefId,
                                    BayMask = newBayMask,
                                    ShareWeight = 0f,
                                    Replica1StorageRefId = peer1 != null ? peer1.StorageRefId : 0L,
                                    Replica1BayMask = peer1Mask,
                                    Replica1DirtyGb = 0f,
                                    Replica2StorageRefId = peer2 != null ? peer2.StorageRefId : 0L,
                                    Replica2BayMask = peer2Mask,
                                    Replica2DirtyGb = 0f,
                                    ReplicaFlags = 0
                                });
                            }
                        }
                    }
                }
            }

            // Apply cold-block-conserving growth across all extents using headroom-bounded write weights
            int active = ComputeContractWriteWeightsForExtents(c, net, _rwWeightsScratch, _rwArraysScratch);
            if (active <= 0) return;

            MsrStoragePlacementMath.ApplyColdBlockConservingGrowth(c.VolumeExtents, oldTotalLiveTb, deltaLiveTb, _rwWeightsScratch);

            // Immediately account deltaLiveTb on each absorbing array (and its HA peers) so subsequent contracts in the same tick see fresh headroom
            int count = Math.Min(c.VolumeExtents.Count, MsrStoragePlacementMath.MaxPoolStripeWidth);
            for (int i = 0; i < count; i++)
            {
                MsrStorageArrayState arr = _rwArraysScratch[i];
                float w = _rwWeightsScratch[i];
                if (arr == null || w <= 0.00001f) continue;
                float addTb = deltaLiveTb * w;
                arr.LiveUsedTb += addTb;

                MsrVolumeExtent ext = c.VolumeExtents[i];
                if (ext.Replica1StorageRefId != 0L && ext.Replica1DirtyGb <= MsrStorageHaMirrorMath.SyncDirtyEpsilonGb &&
                    MsrStorageVolumeScheduler.IsStorageReachableInGroup(net, c.GroupName, ext.Replica1StorageRefId, out MsrStorageArrayState r1Arr))
                    r1Arr.LiveUsedTb += addTb;
                if (ext.Replica2StorageRefId != 0L && ext.Replica2DirtyGb <= MsrStorageHaMirrorMath.SyncDirtyEpsilonGb &&
                    MsrStorageVolumeScheduler.IsStorageReachableInGroup(net, c.GroupName, ext.Replica2StorageRefId, out MsrStorageArrayState r2Arr))
                    r2Arr.LiveUsedTb += addTb;
            }
        }

        public static void AddContractLiveIoToExtents(MsrActiveContract c, MsrNetworkBucket net, float ioGbps)
        {
            if (c == null || net == null || ioGbps <= 0.0001f) return;
            AddContractLiveReadWriteIoToExtents(c, net, ioGbps * 0.55f, ioGbps * 0.45f, 0.5f);
        }

        public static void AddExtentListLiveReadWriteIo(
            List<MsrVolumeExtent> extents,
            MsrNetworkBucket net,
            string expectedGroup,
            float readGBps,
            float writeGBps)
        {
            if (extents == null || net == null || (readGBps <= 0.0001f && writeGBps <= 0.0001f)) return;
            for (int i = 0; i < extents.Count; i++)
            {
                MsrVolumeExtent ext = extents[i];
                if (ext.NeedsResync) continue;
                if (MsrStorageVolumeScheduler.IsStorageReachableInGroup(net, expectedGroup, ext.StorageRefId, out MsrStorageArrayState arr))
                {
                    float r = readGBps * ext.ShareWeight;
                    float w = writeGBps * ext.ShareWeight;
                    arr.LiveReadIoGbps += r;
                    arr.LiveWriteIoGbps += w;
                    arr.LiveIoGbps += (r + w);
                }
            }
        }

        public static void AddExtentListLiveIo(List<MsrVolumeExtent> extents, MsrNetworkBucket net, string expectedGroup, float ioGbps)
        {
            if (extents == null || net == null || ioGbps <= 0.0001f) return;
            AddExtentListLiveReadWriteIo(extents, net, expectedGroup, ioGbps * 0.50f, ioGbps * 0.50f);
        }
    }
}
