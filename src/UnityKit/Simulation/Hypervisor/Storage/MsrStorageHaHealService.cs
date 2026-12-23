using System;
using System.Collections.Generic;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Stage 3 Host-Level Storage Redundancy: Multi-Host HA Storage (<c>RF=2</c> Mirror &amp; <c>RF=3</c> Quorum).
    /// Handles same-tick 0.0 s SyncHealthy replica promotion, per-bay replica reservations (supporting Stripe + RF=2/3),
    /// 2x/3x synchronous write wear + cross-rack East-West LAN traffic &amp; saturation latency, fast delta rejoin (&lt;= 30 s)
    /// vs. cross-peer auto re-replication (&gt; 30 s or dismantle/drain), and replica-aware Maintenance Drain.
    /// Zero heap allocations on steady-state 0.5 s ticks.
    /// </summary>
    internal static class MsrStorageHaHealService
    {
        private static readonly List<MsrStorageArrayState> _poolPeersScratch = new List<MsrStorageArrayState>(16);
        private static readonly List<MsrStorageArrayState> _bucketPoolArraysScratch = new List<MsrStorageArrayState>(16);
        private static readonly List<string> _bucketPoolsScratch = new List<string>(8);
        private static readonly Func<long, bool> _isFencedPredicate = MsrStorageVolumeScheduler.IsStorageFencedForMaintenance;

        internal static void ResetScratchState()
        {
            _poolPeersScratch.Clear();
            _bucketPoolArraysScratch.Clear();
            _bucketPoolsScratch.Clear();
        }

        // =====================================================================
        // REDUNDANCY MODE CONFIGURATION COMMAND (SetPoolRedundancyMode)
        // =====================================================================
        public static bool TrySetPoolRedundancyMode(
            long scopeId,
            string groupName,
            string poolNameRaw,
            MsrStoragePoolRedundancyMode newMode,
            out string feedback)
        {
            feedback = string.Empty;
            string cleanGroup = MsrServerGroups.SanitizeGroupName(groupName);
            if (string.IsNullOrEmpty(cleanGroup))
            {
                feedback = "Invalid cluster name.";
                return false;
            }

            string cleanPool = MsrStorageArrayMath.SanitizePoolName(poolNameRaw);
            string dispPool = MsrStorageArrayMath.FormatPoolDisplayName(cleanPool);

            if (newMode != MsrStoragePoolRedundancyMode.SingleHostOpenZfs &&
                !MsrResearchEngine.IsUnlocked(MsrResearchNodeId.HaDistributedSanT3))
            {
                feedback = "Research 'Multi-Host HA Storage (RF=2 / RF=3)' (FW T3) first to enable HA zpools.";
                return false;
            }

            MsrStoragePoolRedundancyMode curMode = MsrHypervisorContext.GetStoragePoolRedundancyMode(scopeId, cleanGroup, cleanPool);
            if (curMode == newMode)
            {
                feedback = $"'{dispPool}' is already configured as {MsrStorageHaMirrorMath.FormatRedundancyModeShort(newMode)}.";
                return true;
            }

            // Require 0 hosted ZVOL data on the pool (matching VDEV topology reformat rule)
            if (DoesPoolHoldHostedZvolData(scopeId, cleanGroup, cleanPool))
            {
                feedback = $"Cannot change Host Redundancy on '{dispPool}' while hosting ZVOL datasets — migrate ZVOLs out of '{dispPool}' first.";
                return false;
            }

            if (!MsrHypervisorContext.SetStoragePoolRedundancyMode(scopeId, cleanGroup, cleanPool, newMode))
            {
                feedback = $"Could not update Host Redundancy for '{dispPool}'.";
                return false;
            }

            MsrHypervisorContext.TickAccumulator = MsrHypervisorContext.TickIntervalSeconds;
            MsrHypervisorContext.StateRevision++;
            MsrHypervisorContext.RequestImmediateNetworkSync();
            feedback = $"Set '{dispPool}' Host Redundancy to {MsrStorageHaMirrorMath.FormatRedundancyModeShort(newMode)}.";
            return true;
        }

        // =====================================================================
        // SAME-TICK RECONCILIATION: PROMOTION, PEER BINDING & REPLICA RESERVATION
        // =====================================================================
        /// <summary>
        /// Evaluates HA replica health, promotes a SyncHealthy replica in-place on Primary outage (0.0 s downtime!),
        /// binds missing replica peers when healthy unfenced shelves are available, and reserves replica capacity.
        /// Returns false ONLY if this is an HA extent whose copies are all offline or stale (no SyncHealthy copy).
        /// </summary>
        public static bool ReconcileExtentHaState(
            MsrVolumeExtent ext,
            MsrNetworkBucket net,
            string grpName,
            float extAllocTb,
            float extLiveTb,
            float effThin,
            bool isInitialBind,
            out bool isHaPool,
            out bool hasSyncHealthyCopy)
        {
            isHaPool = false;
            hasSyncHealthyCopy = true;
            if (ext == null || net == null || ext.NeedsResync) return true;

            string poolKey = ResolveExtentPoolKey(ext);
            MsrStoragePoolRedundancyMode mode = MsrHypervisorContext.GetStoragePoolRedundancyMode(net.ScopeId, grpName, poolKey);
            int rf = MsrStorageHaMirrorMath.GetReplicationFactor(mode);

            // Enforce disjoint-host and same-pool invariants:
            // - Moving into an RF=1 pool clears any stale replicas so old-pool shelves never stay reserved
            // - Moving into an RF=2 pool clears any extra Replica2 slot
            // - Never allow Primary == Replica1/2, Replica1 == Replica2, or cross-pool replica leaks
            if (rf <= 1)
            {
                if (ext.HasAnyReplica)
                    ClearAllReplicaSlots(ext);
                return true;
            }
            SanitizeExtentReplicaSlots(ext, rf, poolKey);

            isHaPool = true;

            bool pHwOk = IsSlotReachableAndHealthy(net, grpName, ext.StorageRefId, ext.BayMask, out MsrStorageArrayState pArr);
            bool r1HwOk = ext.Replica1StorageRefId != 0L &&
                          IsSlotReachableAndHealthy(net, grpName, ext.Replica1StorageRefId, ext.Replica1BayMask, out _);
            bool r2HwOk = ext.Replica2StorageRefId != 0L &&
                          IsSlotReachableAndHealthy(net, grpName, ext.Replica2StorageRefId, ext.Replica2BayMask, out _);

            // Same-tick 0.0 s promotion if Primary is offline/faulted/stale and a SyncHealthy replica exists!
            hasSyncHealthyCopy = MsrStorageHaMirrorMath.EvaluateAndPromoteSyncHealthyCopy(
                ext, pHwOk, r1HwOk, r2HwOk, out bool promoted);
            if (promoted)
            {
                MsrHypervisorContext.StateRevision++;
                pHwOk = IsSlotReachableAndHealthy(net, grpName, ext.StorageRefId, ext.BayMask, out pArr);
            }

            // Bind missing replica slots onto distinct healthy unfenced shelves in the same HA zpool
            if (rf >= 2 && hasSyncHealthyCopy && (ext.Replica1StorageRefId == 0L || (rf >= 3 && ext.Replica2StorageRefId == 0L)))
            {
                CollectHealthyPoolPeersInBucket(net, grpName, poolKey, _poolPeersScratch);
                if (ext.Replica1StorageRefId == 0L)
                {
                    MsrStorageArrayState peer1 = MsrStorageHaMirrorMath.PickBestReplicaPeer(
                        _poolPeersScratch, net.StorageFaultDomains, ext.StorageRefId, ext.Replica2StorageRefId, extLiveTb,
                        _isFencedPredicate, ext.MovingToStorageRefId);
                    if (peer1 != null)
                    {
                        ext.Replica1StorageRefId = peer1.StorageRefId;
                        ext.Replica1BayMask = peer1.Mode == MsrRaidMode.Jbod
                            ? MsrStorageVolumeScheduler.SelectJbodBayMask(peer1, Math.Max(extAllocTb, extLiveTb), effThin)
                            : (byte)0xFF;
                        ext.Replica1DirtyGb = (isInitialBind || extLiveTb <= 0.01f)
                            ? 0f
                            : MsrStorageArrayMath.ComputeMoveTotalGb(extLiveTb);
                        if (ext.Replica1DirtyGb > 0.001f)
                            ext.ReplicaFlags |= MsrVolumeExtent.FlagHealing;
                    }
                }
                if (rf >= 3 && ext.Replica2StorageRefId == 0L)
                {
                    MsrStorageArrayState peer2 = MsrStorageHaMirrorMath.PickBestReplicaPeer(
                        _poolPeersScratch, net.StorageFaultDomains, ext.StorageRefId, ext.Replica1StorageRefId, extLiveTb,
                        _isFencedPredicate, ext.MovingToStorageRefId);
                    if (peer2 != null)
                    {
                        ext.Replica2StorageRefId = peer2.StorageRefId;
                        ext.Replica2BayMask = peer2.Mode == MsrRaidMode.Jbod
                            ? MsrStorageVolumeScheduler.SelectJbodBayMask(peer2, Math.Max(extAllocTb, extLiveTb), effThin)
                            : (byte)0xFF;
                        ext.Replica2DirtyGb = (isInitialBind || extLiveTb <= 0.01f)
                            ? 0f
                            : MsrStorageArrayMath.ComputeMoveTotalGb(extLiveTb);
                        if (ext.Replica2DirtyGb > 0.001f)
                            ext.ReplicaFlags |= MsrVolumeExtent.FlagHealing;
                    }
                }
            }

            // Reserve replica capacities on Replica1 and Replica2 (per-bay for Stripe!)
            ReserveReplicaSlot(net, grpName, ext.Replica1StorageRefId, ref ext.Replica1BayMask, ref ext.Replica1DirtyGb, ref ext.ReplicaFlags, extAllocTb, extLiveTb, effThin);
            ReserveReplicaSlot(net, grpName, ext.Replica2StorageRefId, ref ext.Replica2BayMask, ref ext.Replica2DirtyGb, ref ext.ReplicaFlags, extAllocTb, extLiveTb, effThin);

            return hasSyncHealthyCopy;
        }

        private static void ReserveReplicaSlot(
            MsrNetworkBucket net,
            string grpName,
            long replicaRefId,
            ref byte replicaBayMask,
            ref float replicaDirtyGb,
            ref byte replicaFlags,
            float extAllocTb,
            float extLiveTb,
            float effThin)
        {
            if (replicaRefId == 0L) return;
            if (!MsrStorageVolumeScheduler.IsStorageReachableInGroup(net, grpName, replicaRefId, out MsrStorageArrayState rArr))
                return;
            if (rArr.Health == MsrArrayHealth.Offline || rArr.Health == MsrArrayHealth.Empty)
                return;

            if (rArr.Mode == MsrRaidMode.Jbod)
            {
                byte activeMask = MsrStorageTopologyMath.GetActiveMemberBayMask(rArr);
                if (activeMask != 0 && (replicaBayMask & activeMask) != replicaBayMask)
                {
                    byte prevMask = replicaBayMask;
                    if ((replicaBayMask & activeMask) == 0)
                        replicaBayMask = MsrStorageVolumeScheduler.SelectJbodBayMask(rArr, Math.Max(extAllocTb, extLiveTb), effThin);
                    else
                        replicaBayMask &= activeMask;

                    // Any lost/reassigned JBOD bay means this replica is missing blocks and MUST NOT appear SyncHealthy!
                    if (MsrHypervisorContext.WorldLoadGraceRemainingSec <= 0f && prevMask != 0 && extLiveTb > 0.01f)
                    {
                        float fullHeal = Math.Max(1f, MsrStorageArrayMath.ComputeMoveTotalGb(extLiveTb));
                        if (replicaDirtyGb < fullHeal) replicaDirtyGb = fullHeal;
                        replicaFlags |= MsrVolumeExtent.FlagHealing;
                    }
                }
            }
            else
            {
                replicaBayMask = 0xFF;
            }

            MsrStorageVolumeScheduler.ReserveExtentCapacity(rArr, replicaBayMask, extAllocTb, extLiveTb, isMoving: false);
        }

        // =====================================================================
        // TICK-0 STAGE 3 DESTRUCTIVE DATA-LOSS INTERCEPTION
        // =====================================================================
        /// <summary>
        /// Intercepts destructive loss (dismantle or VDEV fault / reckless SSD pull) on an HA extent.
        /// Returns true if a surviving SyncHealthy peer absorbed the loss at 0.0 s downtime and 0 data loss!
        /// </summary>
        public static bool TrySurviveExtentDestruction(
            MsrVolumeExtent ext,
            long destroyedStorageRefId,
            byte affectedBayMask,
            MsrStorageDataLossCause cause,
            float extLiveTb = 0f)
        {
            if (ext == null || !ext.HasAnyReplica) return false;

            bool pOk = ext.StorageRefId != 0L && ext.StorageRefId != destroyedStorageRefId &&
                       IsLiveServerArrayHealthy(ext.StorageRefId, ext.BayMask);
            bool r1Ok = ext.Replica1StorageRefId != 0L && ext.Replica1StorageRefId != destroyedStorageRefId &&
                        IsLiveServerArrayHealthy(ext.Replica1StorageRefId, ext.Replica1BayMask);
            bool r2Ok = ext.Replica2StorageRefId != 0L && ext.Replica2StorageRefId != destroyedStorageRefId &&
                        IsLiveServerArrayHealthy(ext.Replica2StorageRefId, ext.Replica2BayMask);

            bool detach = cause == MsrStorageDataLossCause.StorageHostDismantled;
            float fullHealGb = extLiveTb > 0.001f ? MsrStorageArrayMath.ComputeMoveTotalGb(extLiveTb) : 1f;
            bool survived = MsrStorageHaMirrorMath.TrySurviveCopyDestruction(
                ext, destroyedStorageRefId, affectedBayMask, pOk, r1Ok, r2Ok, detach, fullHealGb);
            if (survived)
            {
                MsrHypervisorContext.StateRevision++;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Marks any HA replica slot referencing <paramref name="storageRefId"/> as requiring a full heal
        /// (used when drives are removed/reinitialized on an InMaintenance HA shelf so blank SSDs never masquerade as SyncHealthy).
        /// </summary>
        internal static void MarkReplicaDirtyForShelf(long storageRefId)
        {
            if (storageRefId == 0L) return;
            for (int ci = 0; ci < MsrHypervisorContext.ActiveContracts.Count; ci++)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[ci];
                if (c == null || c.Phase == MsrContractPhase.Completed || c.Phase == MsrContractPhase.Failed) continue;
                float totalLive = Math.Max(0.1f, c.TotalLiveStorageTb);
                for (int ei = 0; ei < c.VolumeExtents.Count; ei++)
                {
                    MsrVolumeExtent ext = c.VolumeExtents[ei];
                    if (ext.NeedsResync) continue;
                    float fullGb = MsrStorageArrayMath.ComputeMoveTotalGb(totalLive * ext.ShareWeight);
                    if (ext.Replica1StorageRefId == storageRefId)
                    {
                        ext.Replica1DirtyGb = Math.Max(ext.Replica1DirtyGb, fullGb);
                        ext.ReplicaFlags |= MsrVolumeExtent.FlagHealing;
                    }
                    if (ext.Replica2StorageRefId == storageRefId)
                    {
                        ext.Replica2DirtyGb = Math.Max(ext.Replica2DirtyGb, fullGb);
                        ext.ReplicaFlags |= MsrVolumeExtent.FlagHealing;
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
                    if (ext.NeedsResync) continue;
                    if (ext.Replica1StorageRefId == storageRefId)
                    {
                        ext.Replica1DirtyGb = Math.Max(ext.Replica1DirtyGb, 20f);
                        ext.ReplicaFlags |= MsrVolumeExtent.FlagHealing;
                    }
                    if (ext.Replica2StorageRefId == storageRefId)
                    {
                        ext.Replica2DirtyGb = Math.Max(ext.Replica2DirtyGb, 20f);
                        ext.ReplicaFlags |= MsrVolumeExtent.FlagHealing;
                    }
                }
            }
        }

        // =====================================================================
        // SYNCHRONOUS 2x/3x WRITE WEAR, DIRTY TRACKING & CROSS-RACK LAN ROUTING
        // =====================================================================
        public static void RouteReplicaWritesAndDirtyTracking(
            MsrVolumeExtent ext,
            MsrNetworkBucket net,
            string grpName,
            float shareWrittenGb,
            float extLiveGb,
            float dt)
        {
            if (ext == null || net == null || !ext.HasAnyReplica || shareWrittenGb <= 0.0001f)
                return;

            long primaryRack = net.StorageFaultDomains.TryGetValue(ext.StorageRefId, out var pDom) ? pDom.RackRefId : 0L;
            MsrStorageArrayState pArr = MsrHypervisorContext.GetStorageArrayState(ext.StorageRefId);
            float writeRateGBps = dt > 0.0001f ? (shareWrittenGb / dt) : 0f;

            // Replica 1
            if (ext.Replica1StorageRefId != 0L)
                ApplyReplicaWriteOrDirty(net, grpName, pArr, ext.Replica1StorageRefId, ext.Replica1BayMask, primaryRack, shareWrittenGb, writeRateGBps, extLiveGb, ref ext.Replica1DirtyGb);

            // Replica 2
            if (ext.Replica2StorageRefId != 0L)
                ApplyReplicaWriteOrDirty(net, grpName, pArr, ext.Replica2StorageRefId, ext.Replica2BayMask, primaryRack, shareWrittenGb, writeRateGBps, extLiveGb, ref ext.Replica2DirtyGb);
        }

        private static void ApplyReplicaWriteOrDirty(
            MsrNetworkBucket net,
            string grpName,
            MsrStorageArrayState pArr,
            long repRefId,
            byte repBayMask,
            long primaryRackRefId,
            float shareWrittenGb,
            float writeRateGBps,
            float extLiveGb,
            ref float repDirtyGb)
        {
            bool hwOk = IsSlotReachableAndHealthy(net, grpName, repRefId, repBayMask, out MsrStorageArrayState rArr);
            if (hwOk && repDirtyGb <= MsrStorageHaMirrorMath.SyncDirtyEpsilonGb)
            {
                // Synchronous mirror write: authentic SSD TBW wear + live I/O + East-West cross-rack LAN draw
                MsrStorageTopologyMath.AccumulateWriteGb(rArr, repBayMask, shareWrittenGb, allowWriteAmp: true);
                rArr.LiveWriteIoGbps += writeRateGBps;
                rArr.LiveIoGbps += writeRateGBps;

                long repRack = net.StorageFaultDomains.TryGetValue(repRefId, out var rDom) ? rDom.RackRefId : 0L;
                if (primaryRackRefId != 0L && repRack != 0L && repRack != primaryRackRefId)
                {
                    net.ActiveLanTrafficGBps += writeRateGBps;
                    net.LiveSanReplicationLanGBps += writeRateGBps;
                    net.LiveSyncHaReplicationLanGBps += writeRateGBps;
                    rArr.HadCrossRackSyncWriteThisTick = true;
                    if (pArr != null) pArr.HadCrossRackSyncWriteThisTick = true;
                }
            }
            else
            {
                // Offline or still catching up: track dirty delta capped at full-heal transfer size (ComputeMoveTotalGb)
                float cap = Math.Max(1f, MsrStorageArrayMath.ComputeMoveTotalGb(extLiveGb / 1024f));
                repDirtyGb = Math.Min(cap, repDirtyGb + shareWrittenGb);
            }
        }

        // =====================================================================
        // PASS D TICK: FAST DELTA REJOIN, 30s CROSS-PEER AUTO-HEAL & LAN LATENCY
        // =====================================================================
        public static void TickHaSelfHealingAndLanLatency(
            List<MsrNetworkBucket> buckets,
            Dictionary<MsrNetworkBucket, List<MsrActiveContract>> contractsByBucket,
            float dt)
        {
            if (buckets == null || dt <= 0f) return;

            // Clear stale SanReplicationDelayMs on powered-off, unassigned, bridge-held, or idle shelves
            foreach (var kv in MsrHypervisorContext.StorageArraysByRefId)
            {
                MsrStorageArrayState arr = kv.Value;
                if (arr == null) continue;
                if (!arr.IsOnlineThisTick || string.IsNullOrEmpty(arr.ActiveGroupName) || !arr.HadCrossRackSyncWriteThisTick)
                    arr.SanReplicationDelayMs = 0f;
            }

            for (int b = 0; b < buckets.Count; b++)
            {
                MsrNetworkBucket net = buckets[b];
                if (net == null || net.HasPendingBridgeMerge) continue;

                // 1. Heal contract HA extents
                if (contractsByBucket.TryGetValue(net, out var netContracts) && netContracts != null)
                {
                    for (int ci = 0; ci < netContracts.Count; ci++)
                    {
                        MsrActiveContract c = netContracts[ci];
                        if (c == null || c.Phase == MsrContractPhase.Completed || c.Phase == MsrContractPhase.Failed) continue;
                        float effThin = MsrHypervisorContext.NormalizeSanThinRatio(MsrHypervisorContext.GetGroupSanThinRatio(net.ScopeId, c.GroupName));
                        for (int ei = 0; ei < c.VolumeExtents.Count; ei++)
                        {
                            MsrVolumeExtent ext = c.VolumeExtents[ei];
                            if (ext.NeedsResync) continue;
                            float extAlloc = Math.Max(0.1f, c.TotalStorageTb * ext.ShareWeight);
                            float extLive = Math.Max(0.05f, c.TotalLiveStorageTb * ext.ShareWeight);
                            StepExtentHaHealing(net, c.GroupName, ext, extAlloc, extLive, effThin, dt);
                        }
                    }
                }

                // 2. Heal R&D Lab HA extents
                foreach (string grpName in net.AllGroupNames)
                {
                    string scopedKey = MsrHypervisorContext.MakeScopedGroupKey(net.ScopeId, grpName);
                    float rdTb = MsrResearchEngine.GetGroupRdStorageUsedTb(net.ScopeId, grpName);
                    if (rdTb <= 0.01f || string.IsNullOrEmpty(scopedKey)) continue;
                    if (MsrHypervisorContext.RdVolumeExtentsByGroup.TryGetValue(scopedKey, out var rlist) && rlist != null)
                    {
                        for (int ei = 0; ei < rlist.Count; ei++)
                        {
                            MsrVolumeExtent ext = rlist[ei];
                            float extTb = Math.Max(0.1f, rdTb * ext.ShareWeight);
                            StepExtentHaHealing(net, grpName, ext, extTb, extTb, 1.0f, dt);
                        }
                    }
                }

                // 3. Stamp synchronous cross-rack replication LAN latency ONLY from Stage 3 synchronous cross-rack writes
                //    onto arrays that actually participated in cross-rack sync writes this tick (carried over for next tick's Pass B/C!)
                float syncLanDelayMs = net.LiveSyncHaReplicationLanGBps > 0.001f
                    ? MsrStorageHaMirrorMath.ComputeSyncReplicationLanDelayMs(net.ActiveLanTrafficGBps, net.TotalLanFabricGbps)
                    : 0f;
                foreach (var kv in net.StorageByGroup)
                {
                    string grpName = kv.Key;
                    var slist = kv.Value;
                    if (slist == null) continue;
                    for (int i = 0; i < slist.Count; i++)
                    {
                        MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(slist[i].HostRefId);
                        if (arr == null) continue;
                        if (!arr.IsOnlineThisTick || syncLanDelayMs <= 0.01f || !arr.HadCrossRackSyncWriteThisTick)
                        {
                            arr.SanReplicationDelayMs = 0f;
                            continue;
                        }
                        MsrStoragePoolRedundancyMode rMode = MsrHypervisorContext.GetStoragePoolRedundancyMode(net.ScopeId, grpName, arr.PoolName);
                        arr.SanReplicationDelayMs = rMode != MsrStoragePoolRedundancyMode.SingleHostOpenZfs ? syncLanDelayMs : 0f;
                    }
                }
            }
        }

        private static void StepExtentHaHealing(
            MsrNetworkBucket net,
            string grpName,
            MsrVolumeExtent ext,
            float extAllocTb,
            float extLiveTb,
            float effThin,
            float dt)
        {
            string poolKey = ResolveExtentPoolKey(ext);
            MsrStoragePoolRedundancyMode mode = MsrHypervisorContext.GetStoragePoolRedundancyMode(net.ScopeId, grpName, poolKey);
            int rf = MsrStorageHaMirrorMath.GetReplicationFactor(mode);
            if (rf <= 1) return;

            bool pOk = IsSlotReachableAndHealthy(net, grpName, ext.StorageRefId, ext.BayMask, out MsrStorageArrayState pArr);
            if (!pOk || ext.PrimaryDirtyGb > MsrStorageHaMirrorMath.SyncDirtyEpsilonGb)
                return; // Need a SyncHealthy Primary to stream heal blocks from

            MsrStorageArrayState r1Arr = null;
            bool r1Ok = ext.Replica1StorageRefId != 0L && IsSlotReachableAndHealthy(net, grpName, ext.Replica1StorageRefId, ext.Replica1BayMask, out r1Arr);
            MsrStorageArrayState r2Arr = null;
            bool r2Ok = rf >= 3 && ext.Replica2StorageRefId != 0L && IsSlotReachableAndHealthy(net, grpName, ext.Replica2StorageRefId, ext.Replica2BayMask, out r2Arr);

            bool anySlotMissingOrDown = (rf >= 2 && (ext.Replica1StorageRefId == 0L || !r1Ok)) ||
                                        (rf >= 3 && (ext.Replica2StorageRefId == 0L || !r2Ok));
            if (anySlotMissingOrDown)
                ext.OutageGraceSec += dt;
            else
                ext.OutageGraceSec = 0f;

            // Cross-peer auto re-replication once OutageGraceSec >= 30 s (or draining slot)
            bool r1Draining = ext.Replica1StorageRefId != 0L && MsrStorageVolumeScheduler.IsStorageFencedForMaintenance(ext.Replica1StorageRefId);
            bool r2Draining = ext.Replica2StorageRefId != 0L && MsrStorageVolumeScheduler.IsStorageFencedForMaintenance(ext.Replica2StorageRefId);
            bool graceExpired = ext.OutageGraceSec >= MsrStorageHaMirrorMath.HaOutageGraceSec;
            bool needR1Rebind = rf >= 2 && (ext.Replica1StorageRefId == 0L || r1Draining || (!r1Ok && graceExpired));
            bool needR2Rebind = rf >= 3 && (ext.Replica2StorageRefId == 0L || r2Draining || (!r2Ok && graceExpired));

            if (needR1Rebind || needR2Rebind)
            {
                CollectHealthyPoolPeersInBucket(net, grpName, poolKey, _poolPeersScratch);
                if (needR1Rebind)
                {
                    MsrStorageArrayState newPeer = MsrStorageHaMirrorMath.PickBestReplicaPeer(
                        _poolPeersScratch, net.StorageFaultDomains, ext.StorageRefId, ext.Replica2StorageRefId, extLiveTb,
                        _isFencedPredicate, ext.MovingToStorageRefId);
                    if (newPeer != null && newPeer.StorageRefId != ext.Replica1StorageRefId)
                    {
                        ext.Replica1StorageRefId = newPeer.StorageRefId;
                        ext.Replica1BayMask = newPeer.Mode == MsrRaidMode.Jbod
                            ? MsrStorageVolumeScheduler.SelectJbodBayMask(newPeer, Math.Max(extAllocTb, extLiveTb), effThin)
                            : (byte)0xFF;
                        ext.Replica1DirtyGb = MsrStorageArrayMath.ComputeMoveTotalGb(extLiveTb);
                        newPeer.PendingIncomingLiveTb += extLiveTb;
                        r1Ok = true;
                        r1Arr = newPeer;
                        MsrHypervisorContext.StateRevision++;
                    }
                }
                if (needR2Rebind)
                {
                    MsrStorageArrayState newPeer = MsrStorageHaMirrorMath.PickBestReplicaPeer(
                        _poolPeersScratch, net.StorageFaultDomains, ext.StorageRefId, ext.Replica1StorageRefId, extLiveTb,
                        _isFencedPredicate, ext.MovingToStorageRefId);
                    if (newPeer != null && newPeer.StorageRefId != ext.Replica2StorageRefId)
                    {
                        ext.Replica2StorageRefId = newPeer.StorageRefId;
                        ext.Replica2BayMask = newPeer.Mode == MsrRaidMode.Jbod
                            ? MsrStorageVolumeScheduler.SelectJbodBayMask(newPeer, Math.Max(extAllocTb, extLiveTb), effThin)
                            : (byte)0xFF;
                        ext.Replica2DirtyGb = MsrStorageArrayMath.ComputeMoveTotalGb(extLiveTb);
                        newPeer.PendingIncomingLiveTb += extLiveTb;
                        r2Ok = true;
                        r2Arr = newPeer;
                        MsrHypervisorContext.StateRevision++;
                    }
                }
                if ((rf < 2 || (ext.Replica1StorageRefId != 0L && r1Ok)) &&
                    (rf < 3 || (ext.Replica2StorageRefId != 0L && r2Ok)))
                {
                    ext.OutageGraceSec = 0f;
                }
            }

            // Fast delta rejoin / full background healing stream from Primary -> dirty online replica(s)
            bool healingAny = false;
            if (rf >= 2 && r1Ok && ext.Replica1DirtyGb > MsrStorageHaMirrorMath.SyncDirtyEpsilonGb)
            {
                StreamHealDelta(net, pArr, r1Arr, ext.Replica1BayMask, ref ext.Replica1DirtyGb, dt);
                if (ext.Replica1DirtyGb > MsrStorageHaMirrorMath.SyncDirtyEpsilonGb) healingAny = true;
            }
            if (rf >= 3 && r2Ok && ext.Replica2DirtyGb > MsrStorageHaMirrorMath.SyncDirtyEpsilonGb)
            {
                StreamHealDelta(net, pArr, r2Arr, ext.Replica2BayMask, ref ext.Replica2DirtyGb, dt);
                if (ext.Replica2DirtyGb > MsrStorageHaMirrorMath.SyncDirtyEpsilonGb) healingAny = true;
            }

            if (healingAny) ext.ReplicaFlags |= MsrVolumeExtent.FlagHealing;
            else ext.ReplicaFlags &= unchecked((byte)~MsrVolumeExtent.FlagHealing);
        }

        private static void StreamHealDelta(
            MsrNetworkBucket net,
            MsrStorageArrayState srcArr,
            MsrStorageArrayState dstArr,
            byte dstBayMask,
            ref float dirtyGb,
            float dt)
        {
            if (srcArr == null || dstArr == null || dirtyGb <= 0.001f) return;

            float srcSpare = Math.Max(0.25f, srcArr.EffectiveIoGbps * 0.68f - Math.Max(0f, srcArr.LiveIoGbps - srcArr.BackgroundMoveIoGbps));
            float dstSpare = Math.Max(0.25f, dstArr.EffectiveIoGbps * 0.68f - Math.Max(0f, dstArr.LiveIoGbps - dstArr.BackgroundMoveIoGbps));
            float rateGBps = Math.Min(srcSpare, dstSpare);

            long srcRack = net.StorageFaultDomains.TryGetValue(srcArr.StorageRefId, out var sDom) ? sDom.RackRefId : 0L;
            long dstRack = net.StorageFaultDomains.TryGetValue(dstArr.StorageRefId, out var dDom) ? dDom.RackRefId : 0L;
            bool crossRack = srcRack != 0L && dstRack != 0L && srcRack != dstRack;
            if (crossRack)
            {
                if (net.TotalLanFabricGbps <= 0.01f)
                    return; // No online LAN switch fabric -> stall cross-rack heal cleanly
                float lanCapGBps = net.TotalLanFabricGbps / 8f;
                float freeLanGBps = Math.Max(0.10f, lanCapGBps * 0.85f - net.ActiveLanTrafficGBps);
                rateGBps = Math.Min(rateGBps, freeLanGBps);
            }

            float movedGb = Math.Min(dirtyGb, rateGBps * dt);
            dirtyGb = Math.Max(0f, dirtyGb - movedGb);
            if (dirtyGb <= MsrStorageHaMirrorMath.SyncDirtyEpsilonGb)
                dirtyGb = 0f;

            float actualRate = dt > 0.0001f ? (movedGb / dt) : 0f;
            srcArr.MoveIoGbps += actualRate;
            srcArr.LiveReadIoGbps += actualRate;
            srcArr.LiveIoGbps += actualRate;
            srcArr.BackgroundMoveIoGbps += actualRate;
            dstArr.MoveIoGbps += actualRate;
            dstArr.LiveWriteIoGbps += actualRate;
            dstArr.LiveIoGbps += actualRate;
            dstArr.BackgroundMoveIoGbps += actualRate;
            MsrStorageTopologyMath.AccumulateWriteGb(dstArr, dstBayMask, movedGb, allowWriteAmp: true);

            if (crossRack)
            {
                net.ActiveLanTrafficGBps += actualRate;
                net.LiveSanReplicationLanGBps += actualRate;
            }
        }

        // =====================================================================
        // REPLICA-AWARE MAINTENANCE DRAIN SUPPORT
        // =====================================================================
        /// <summary>
        /// Promotes any HA Primary extents hosted on <paramref name="storageRefId"/> onto their SyncHealthy replica
        /// immediately (0.0 s downtime!), and returns true if the shelf belongs to an HA pool where entering
        /// degraded maintenance (1/2) is permitted because no 3rd shelf exists to absorb the replica copy.
        /// </summary>
        public static bool TryPrepareHaShelfForMaintenance(long storageRefId, long scopeId, string groupName, out bool allowDegradedPark)
        {
            allowDegradedPark = false;
            MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(storageRefId);
            if (arr == null) return false;

            string poolKey = MsrStorageArrayMath.SanitizePoolName(arr.PoolName);
            MsrStoragePoolRedundancyMode mode = MsrHypervisorContext.GetStoragePoolRedundancyMode(scopeId, groupName, poolKey);
            int rf = MsrStorageHaMirrorMath.GetReplicationFactor(mode);
            if (rf <= 1) return false;

            // Count healthy unfenced sibling shelves in this HA pool (O(R) via resolved bucket/cable network)
            int activePeers = CountActiveUnfencedHaPeers(scopeId, groupName, poolKey, storageRefId);
            if (activePeers == 0)
                return false; // Cannot enter maintenance on the last online shelf in an HA pool without losing quorum

            // Promote any Primary extents (Contracts + R&D) on this shelf to their SyncHealthy replica immediately (0.0 s downtime!)
            for (int ci = 0; ci < MsrHypervisorContext.ActiveContracts.Count; ci++)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[ci];
                if (c == null || c.Phase == MsrContractPhase.Completed || c.Phase == MsrContractPhase.Failed) continue;
                PromotePrimaryOffShelfInList(c.VolumeExtents, storageRefId);
            }
            foreach (var kv in MsrHypervisorContext.RdVolumeExtentsByGroup)
                PromotePrimaryOffShelfInList(kv.Value, storageRefId);

            // If pool only has RF shelves total (activePeers < rf), allow parking the replica copy in degraded Maintenance (1/2)
            // while the surviving peer serves 100% of live traffic with 0 downtime!
            allowDegradedPark = activePeers < rf;
            return true;
        }

        private static void PromotePrimaryOffShelfInList(List<MsrVolumeExtent> extents, long storageRefId)
        {
            if (extents == null) return;
            for (int ei = 0; ei < extents.Count; ei++)
            {
                MsrVolumeExtent ext = extents[ei];
                if (ext.StorageRefId != storageRefId || !ext.HasAnyReplica) continue;
                bool r1Ok = ext.Replica1StorageRefId != 0L && IsLiveServerArrayHealthy(ext.Replica1StorageRefId, ext.Replica1BayMask) &&
                            ext.Replica1DirtyGb <= MsrStorageHaMirrorMath.SyncDirtyEpsilonGb;
                bool r2Ok = ext.Replica2StorageRefId != 0L && IsLiveServerArrayHealthy(ext.Replica2StorageRefId, ext.Replica2BayMask) &&
                            ext.Replica2DirtyGb <= MsrStorageHaMirrorMath.SyncDirtyEpsilonGb;
                if (r1Ok) MsrStorageHaMirrorMath.SwapPrimaryWithReplica1(ext);
                else if (r2Ok) MsrStorageHaMirrorMath.SwapPrimaryWithReplica2(ext);
            }
        }

        internal static int CountActiveUnfencedHaPeers(long scopeId, string groupName, string poolKey, long excludeRefId)
        {
            int activePeers = 0;
            MsrNetworkBucket bucket = FindBucketByScopeId(scopeId);
            if (bucket != null && bucket.StorageByGroup.TryGetValue(groupName, out var slist) && slist != null)
            {
                for (int i = 0; i < slist.Count; i++)
                {
                    if (!(slist[i] is MsrStorageServer srv) || srv.IsBeingDestroyed || srv.ReferenceId == excludeRefId) continue;
                    if (MsrStorageVolumeScheduler.IsStorageFencedForMaintenance(srv.ReferenceId)) continue;
                    MsrStorageArrayState pArr = MsrHypervisorContext.GetStorageArrayState(srv.ReferenceId);
                    if (pArr != null && pArr.IsOnlineThisTick && pArr.Health != MsrArrayHealth.Offline && pArr.Health != MsrArrayHealth.Empty &&
                        pArr.UsableTb > 0.01f && string.Equals(MsrStorageArrayMath.SanitizePoolName(pArr.PoolName), poolKey, StringComparison.OrdinalIgnoreCase))
                    {
                        activePeers++;
                    }
                }
                return activePeers;
            }

            foreach (MsrRack12U rack in MsrRack12U.ActiveRacks)
            {
                if (rack == null || rack.IsBeingDestroyed || rack.IsCursor || !rack.IsEffectivelyOnline) continue;
                if (scopeId > 0L && MsrHypervisorContext.GetNetworkScopeId(rack.DataCableNetwork, rack) != scopeId) continue;
                var structs = rack.RailBoard?.Structures;
                if (structs == null) continue;
                for (int i = 0; i < structs.Count; i++)
                {
                    if (!(structs[i] is MsrStorageServer srv) || srv.IsBeingDestroyed || srv.ReferenceId == excludeRefId) continue;
                    if (MsrStorageVolumeScheduler.IsStorageFencedForMaintenance(srv.ReferenceId)) continue;
                    if (!string.Equals(MsrServerGroups.SanitizeGroupName(srv.GroupName), groupName, StringComparison.OrdinalIgnoreCase)) continue;
                    MsrStorageArrayState pArr = MsrHypervisorContext.GetStorageArrayState(srv.ReferenceId);
                    if (pArr != null && pArr.Health != MsrArrayHealth.Offline && pArr.Health != MsrArrayHealth.Empty && pArr.UsableTb > 0.01f &&
                        string.Equals(MsrStorageArrayMath.SanitizePoolName(pArr.PoolName), poolKey, StringComparison.OrdinalIgnoreCase))
                        activePeers++;
                }
            }
            return activePeers;
        }

        internal static MsrNetworkBucket FindBucketByScopeId(long scopeId)
        {
            if (scopeId <= 0L) return null;
            var buckets = MsrHypervisorNetworkTopology.LastBuckets;
            if (buckets == null) return null;
            for (int i = 0; i < buckets.Count; i++)
            {
                if (buckets[i] != null && buckets[i].ScopeId == scopeId)
                    return buckets[i];
            }
            return null;
        }

        /// <summary>
        /// Immediately rebinds any Stage 3 HA Replica1/Replica2 copies off a draining shelf onto healthy unfenced
        /// peers (so Pass A Drain &amp; Move completion does not abort before Pass D runs!).
        /// Returns how many replica slots were rebound off <paramref name="drainingRefId"/>.
        /// </summary>
        public static int TryRebindDrainingHaReplicasOffShelf(long drainingRefId)
        {
            MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(drainingRefId);
            if (arr == null || string.IsNullOrEmpty(arr.ActiveGroupName)) return 0;

            string grpName = arr.ActiveGroupName;
            string poolKey = MsrStorageArrayMath.SanitizePoolName(arr.PoolName);
            MsrNetworkBucket net = null;
            var buckets = MsrHypervisorNetworkTopology.LastBuckets;
            if (buckets != null)
            {
                for (int b = 0; b < buckets.Count; b++)
                {
                    MsrNetworkBucket cand = buckets[b];
                    if (cand != null && !cand.HasPendingBridgeMerge &&
                        MsrStorageVolumeScheduler.IsStorageReachableInGroup(cand, grpName, drainingRefId, out _))
                    {
                        net = cand;
                        break;
                    }
                }
            }
            if (net == null) return 0;

            MsrStoragePoolRedundancyMode mode = MsrHypervisorContext.GetStoragePoolRedundancyMode(net.ScopeId, grpName, poolKey);
            int rf = MsrStorageHaMirrorMath.GetReplicationFactor(mode);
            if (rf <= 1) return 0;

            CollectHealthyPoolPeersInBucket(net, grpName, poolKey, _poolPeersScratch);
            if (_poolPeersScratch.Count == 0) return 0;

            int rebound = 0;
            float effThin = MsrHypervisorContext.NormalizeSanThinRatio(MsrHypervisorContext.GetGroupSanThinRatio(net.ScopeId, grpName));

            var contracts = MsrHypervisorContext.ActiveContracts;
            for (int ci = 0; ci < contracts.Count; ci++)
            {
                MsrActiveContract c = contracts[ci];
                if (c == null || c.Phase == MsrContractPhase.Completed || c.Phase == MsrContractPhase.Failed) continue;
                if (!string.Equals(c.GroupName, grpName, StringComparison.OrdinalIgnoreCase)) continue;
                for (int ei = 0; ei < c.VolumeExtents.Count; ei++)
                {
                    MsrVolumeExtent ext = c.VolumeExtents[ei];
                    if (ext.NeedsResync) continue;
                    if (ext.Replica1StorageRefId != drainingRefId && ext.Replica2StorageRefId != drainingRefId) continue;
                    float extAlloc = Math.Max(0.1f, c.TotalStorageTb * ext.ShareWeight);
                    float extLive = Math.Max(0.05f, c.TotalLiveStorageTb * ext.ShareWeight);
                    rebound += TryRebindSingleExtentReplicaOffShelf(net, ext, drainingRefId, extAlloc, extLive, effThin);
                }
            }

            string scopedKey = MsrHypervisorContext.MakeScopedGroupKey(net.ScopeId, grpName);
            if (!string.IsNullOrEmpty(scopedKey) &&
                MsrHypervisorContext.RdVolumeExtentsByGroup.TryGetValue(scopedKey, out var rlist) &&
                rlist != null)
            {
                float rdTb = MsrResearchEngine.GetGroupRdStorageUsedTb(net.ScopeId, grpName);
                for (int ei = 0; ei < rlist.Count; ei++)
                {
                    MsrVolumeExtent ext = rlist[ei];
                    if (ext.NeedsResync) continue;
                    if (ext.Replica1StorageRefId != drainingRefId && ext.Replica2StorageRefId != drainingRefId) continue;
                    float extTb = Math.Max(0.1f, rdTb * ext.ShareWeight);
                    rebound += TryRebindSingleExtentReplicaOffShelf(net, ext, drainingRefId, extTb, extTb, 1.0f);
                }
            }

            if (rebound > 0)
                MsrHypervisorContext.StateRevision++;
            return rebound;
        }

        private static int TryRebindSingleExtentReplicaOffShelf(
            MsrNetworkBucket net,
            MsrVolumeExtent ext,
            long drainingRefId,
            float extAllocTb,
            float extLiveTb,
            float effThin)
        {
            int count = 0;
            if (ext.Replica1StorageRefId == drainingRefId)
            {
                MsrStorageArrayState newPeer = MsrStorageHaMirrorMath.PickBestReplicaPeer(
                    _poolPeersScratch, net.StorageFaultDomains, ext.StorageRefId, ext.Replica2StorageRefId, extLiveTb,
                    _isFencedPredicate, ext.MovingToStorageRefId);
                if (newPeer != null && newPeer.StorageRefId != drainingRefId)
                {
                    ext.Replica1StorageRefId = newPeer.StorageRefId;
                    ext.Replica1BayMask = newPeer.Mode == MsrRaidMode.Jbod
                        ? MsrStorageVolumeScheduler.SelectJbodBayMask(newPeer, Math.Max(extAllocTb, extLiveTb), effThin)
                        : (byte)0xFF;
                    ext.Replica1DirtyGb = MsrStorageArrayMath.ComputeMoveTotalGb(extLiveTb);
                    ext.ReplicaFlags |= MsrVolumeExtent.FlagHealing;
                    newPeer.PendingIncomingLiveTb += extLiveTb;
                    count++;
                }
            }
            if (ext.Replica2StorageRefId == drainingRefId)
            {
                MsrStorageArrayState newPeer = MsrStorageHaMirrorMath.PickBestReplicaPeer(
                    _poolPeersScratch, net.StorageFaultDomains, ext.StorageRefId, ext.Replica1StorageRefId, extLiveTb,
                    _isFencedPredicate, ext.MovingToStorageRefId);
                if (newPeer != null && newPeer.StorageRefId != drainingRefId)
                {
                    ext.Replica2StorageRefId = newPeer.StorageRefId;
                    ext.Replica2BayMask = newPeer.Mode == MsrRaidMode.Jbod
                        ? MsrStorageVolumeScheduler.SelectJbodBayMask(newPeer, Math.Max(extAllocTb, extLiveTb), effThin)
                        : (byte)0xFF;
                    ext.Replica2DirtyGb = MsrStorageArrayMath.ComputeMoveTotalGb(extLiveTb);
                    ext.ReplicaFlags |= MsrVolumeExtent.FlagHealing;
                    newPeer.PendingIncomingLiveTb += extLiveTb;
                    count++;
                }
            }
            return count;
        }

        /// <summary>
        /// Copies non-colliding Stage 3 HA replica metadata from a source extent onto a newly split moving slice
        /// so DRS / vMotion / pool-drain splits preserve existing mirror copies instead of triggering redundant full heals.
        /// </summary>
        public static void CopyNonCollidingHaReplicas(MsrVolumeExtent src, MsrVolumeExtent dst, long destStorageRefId)
        {
            if (src == null || dst == null || !src.HasAnyReplica) return;
            long r1 = src.Replica1StorageRefId;
            byte r1Mask = src.Replica1BayMask;
            float r1Dirty = src.Replica1DirtyGb;
            if (r1 == dst.StorageRefId || (destStorageRefId != 0L && r1 == destStorageRefId))
            {
                r1 = 0L; r1Mask = 0xFF; r1Dirty = 0f;
            }

            long r2 = src.Replica2StorageRefId;
            byte r2Mask = src.Replica2BayMask;
            float r2Dirty = src.Replica2DirtyGb;
            if (r2 == dst.StorageRefId || r2 == r1 || (destStorageRefId != 0L && r2 == destStorageRefId))
            {
                r2 = 0L; r2Mask = 0xFF; r2Dirty = 0f;
            }

            if (r1 == 0L && r2 != 0L)
            {
                r1 = r2; r1Mask = r2Mask; r1Dirty = r2Dirty;
                r2 = 0L; r2Mask = 0xFF; r2Dirty = 0f;
            }

            dst.Replica1StorageRefId = r1;
            dst.Replica1BayMask = r1Mask;
            dst.Replica1DirtyGb = r1Dirty;
            dst.Replica2StorageRefId = r2;
            dst.Replica2BayMask = r2Mask;
            dst.Replica2DirtyGb = r2Dirty;
            dst.PrimaryDirtyGb = src.PrimaryDirtyGb;
            dst.ReplicaFlags = src.ReplicaFlags;
            dst.OutageGraceSec = src.OutageGraceSec;
        }

        // =====================================================================
        // DISJOINT-HOST EFFECTIVE POOL CAPACITY ROLLUP (FOR BUCKET TOTALS)
        // =====================================================================
        public static float ComputeGroupEffectiveStorageTbInBucket(MsrNetworkBucket net, string grpName, bool excludeRdEvacuated = false)
        {
            if (net == null || !net.StorageByGroup.TryGetValue(grpName, out var slist) || slist == null || slist.Count == 0)
                return 0f;

            _bucketPoolsScratch.Clear();
            for (int i = 0; i < slist.Count; i++)
            {
                long hostId = slist[i].HostRefId;
                if (MsrHypervisorContext.GetHostMaintenanceState(hostId) != MsrHostMaintenanceState.Active)
                    continue;
                MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(hostId);
                if (excludeRdEvacuated && MsrHypervisorContext.RdEvacuatedStorageRefIds.Contains(hostId) && (arr == null || arr.HostedVolumeCount == 0))
                    continue;
                string pk = arr != null ? MsrStorageArrayMath.SanitizePoolName(arr.PoolName) : string.Empty;
                bool found = false;
                for (int j = 0; j < _bucketPoolsScratch.Count; j++)
                {
                    if (string.Equals(_bucketPoolsScratch[j], pk, StringComparison.OrdinalIgnoreCase)) { found = true; break; }
                }
                if (!found) _bucketPoolsScratch.Add(pk);
            }

            float totalEffTb = 0f;
            for (int p = 0; p < _bucketPoolsScratch.Count; p++)
            {
                string pk = _bucketPoolsScratch[p];
                MsrStoragePoolRedundancyMode rMode = MsrHypervisorContext.GetStoragePoolRedundancyMode(net.ScopeId, grpName, pk);
                float sum = 0f, max1 = 0f, max2 = 0f;
                int cnt = 0;
                for (int i = 0; i < slist.Count; i++)
                {
                    long hostId = slist[i].HostRefId;
                    if (MsrHypervisorContext.GetHostMaintenanceState(hostId) != MsrHostMaintenanceState.Active)
                        continue;
                    MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(hostId);
                    if (excludeRdEvacuated && MsrHypervisorContext.RdEvacuatedStorageRefIds.Contains(hostId) && (arr == null || arr.HostedVolumeCount == 0))
                        continue;
                    string apk = arr != null ? MsrStorageArrayMath.SanitizePoolName(arr.PoolName) : string.Empty;
                    if (!string.Equals(apk, pk, StringComparison.OrdinalIgnoreCase)) continue;
                    float tb = net.UnitCapByRefId.TryGetValue(hostId, out var cap) ? cap.StorageTb : 0f;
                    if (tb <= 0.0001f) continue;
                    cnt++;
                    sum += tb;
                    if (tb >= max1) { max2 = max1; max1 = tb; }
                    else if (tb > max2) { max2 = tb; }
                }
                totalEffTb += MsrStorageHaMirrorMath.ComputePoolEffectiveUsableTb(sum, max1, max2, cnt, rMode);
            }
            return totalEffTb;
        }

        // =====================================================================
        // INTERNAL HELPERS
        // =====================================================================
        private static void ClearAllReplicaSlots(MsrVolumeExtent ext)
        {
            ext.Replica1StorageRefId = 0L;
            ext.Replica2StorageRefId = 0L;
            ext.Replica1BayMask = 0xFF;
            ext.Replica2BayMask = 0xFF;
            ext.ReplicaFlags = 0;
            ext.PrimaryDirtyGb = 0f;
            ext.Replica1DirtyGb = 0f;
            ext.Replica2DirtyGb = 0f;
            ext.OutageGraceSec = 0f;
        }

        private static void SanitizeExtentReplicaSlots(MsrVolumeExtent ext, int rf, string primaryPoolKey)
        {
            if (ext.Replica1StorageRefId != 0L)
            {
                bool invalid = ext.Replica1StorageRefId == ext.StorageRefId;
                if (!invalid)
                {
                    MsrStorageArrayState r1 = MsrHypervisorContext.GetStorageArrayState(ext.Replica1StorageRefId);
                    if (r1 != null && !string.Equals(MsrStorageArrayMath.SanitizePoolName(r1.PoolName), primaryPoolKey, StringComparison.OrdinalIgnoreCase))
                        invalid = true;
                }
                if (invalid)
                {
                    ext.Replica1StorageRefId = 0L;
                    ext.Replica1BayMask = 0xFF;
                    ext.Replica1DirtyGb = 0f;
                }
            }

            if (ext.Replica2StorageRefId != 0L)
            {
                bool invalid = rf < 3 ||
                               ext.Replica2StorageRefId == ext.StorageRefId ||
                               ext.Replica2StorageRefId == ext.Replica1StorageRefId;
                if (!invalid)
                {
                    MsrStorageArrayState r2 = MsrHypervisorContext.GetStorageArrayState(ext.Replica2StorageRefId);
                    if (r2 != null && !string.Equals(MsrStorageArrayMath.SanitizePoolName(r2.PoolName), primaryPoolKey, StringComparison.OrdinalIgnoreCase))
                        invalid = true;
                }
                if (invalid)
                {
                    ext.Replica2StorageRefId = 0L;
                    ext.Replica2BayMask = 0xFF;
                    ext.Replica2DirtyGb = 0f;
                }
            }

            // Pack Replica2 into Replica1 if Replica1 was cleared
            if (ext.Replica1StorageRefId == 0L && ext.Replica2StorageRefId != 0L)
            {
                ext.Replica1StorageRefId = ext.Replica2StorageRefId;
                ext.Replica1BayMask = ext.Replica2BayMask;
                ext.Replica1DirtyGb = ext.Replica2DirtyGb;
                ext.Replica2StorageRefId = 0L;
                ext.Replica2BayMask = 0xFF;
                ext.Replica2DirtyGb = 0f;
            }
        }

        private static bool IsSlotReachableAndHealthy(
            MsrNetworkBucket net, string grpName, long storageRefId, byte bayMask, out MsrStorageArrayState arr)
        {
            arr = null;
            if (storageRefId == 0L) return false;
            if (MsrStorageVolumeScheduler.IsStorageQuiescedInMaintenance(storageRefId))
                return false;
            if (!MsrStorageVolumeScheduler.IsStorageReachableInGroup(net, grpName, storageRefId, out arr))
                return false;
            return MsrStorageHaMirrorMath.IsCopySlotHardwareHealthy(arr, bayMask);
        }

        private static bool IsLiveServerArrayHealthy(long storageRefId, byte bayMask)
        {
            if (storageRefId == 0L) return false;
            if (MsrStorageVolumeScheduler.IsStorageQuiescedInMaintenance(storageRefId))
                return false;
            MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(storageRefId);
            if (arr == null || !arr.IsOnlineThisTick) return false;
            return MsrStorageHaMirrorMath.IsCopySlotHardwareHealthy(arr, bayMask);
        }

        private static string ResolveExtentPoolKey(MsrVolumeExtent ext)
        {
            MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(ext.StorageRefId);
            if (arr != null) return MsrStorageArrayMath.SanitizePoolName(arr.PoolName);
            if (ext.Replica1StorageRefId != 0L)
            {
                MsrStorageArrayState r1 = MsrHypervisorContext.GetStorageArrayState(ext.Replica1StorageRefId);
                if (r1 != null) return MsrStorageArrayMath.SanitizePoolName(r1.PoolName);
            }
            return string.Empty;
        }

        private static void CollectHealthyPoolPeersInBucket(
            MsrNetworkBucket net, string grpName, string poolKey, List<MsrStorageArrayState> dst)
        {
            dst.Clear();
            if (net == null || !net.StorageByGroup.TryGetValue(grpName, out var slist) || slist == null)
                return;
            for (int i = 0; i < slist.Count; i++)
            {
                if (!(slist[i] is MsrStorageServer srv) || srv.IsBeingDestroyed) continue;
                MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(srv.ReferenceId);
                if (arr == null || !arr.IsOnlineThisTick || arr.Health == MsrArrayHealth.Offline || arr.Health == MsrArrayHealth.Empty || arr.IsVdevFormatInit || arr.UsableTb <= 0.01f)
                    continue;
                if (string.Equals(MsrStorageArrayMath.SanitizePoolName(arr.PoolName), poolKey, StringComparison.OrdinalIgnoreCase))
                    dst.Add(arr);
            }
        }

        private static bool DoesPoolHoldHostedZvolData(long scopeId, string cleanGroup, string poolKey)
        {
            MsrNetworkBucket bucket = FindBucketByScopeId(scopeId);
            if (bucket != null)
            {
                for (int ri = 0; ri < bucket.Racks.Count; ri++)
                {
                    MsrRack12U rack = bucket.Racks[ri];
                    if (rack == null || rack.IsBeingDestroyed || rack.IsCursor || rack.RailBoard?.Structures == null) continue;
                    var structs = rack.RailBoard.Structures;
                    for (int i = 0; i < structs.Count; i++)
                    {
                        if (!(structs[i] is MsrStorageServer srv) || srv.IsBeingDestroyed) continue;
                        if (!string.Equals(MsrServerGroups.SanitizeGroupName(srv.GroupName), cleanGroup, StringComparison.OrdinalIgnoreCase)) continue;
                        MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(srv.ReferenceId);
                        if (arr != null &&
                            string.Equals(MsrStorageArrayMath.SanitizePoolName(arr.PoolName), poolKey, StringComparison.OrdinalIgnoreCase) &&
                            MsrStoragePoolService.DoesServerHoldHostedData(srv.ReferenceId, arr))
                        {
                            return true;
                        }
                    }
                }
                return false;
            }

            foreach (MsrRack12U rack in MsrRack12U.ActiveRacks)
            {
                if (rack == null || rack.IsBeingDestroyed || rack.IsCursor || rack.RailBoard?.Structures == null) continue;
                if (scopeId > 0L && MsrHypervisorContext.GetNetworkScopeId(rack.DataCableNetwork, rack) != scopeId) continue;
                var structs = rack.RailBoard.Structures;
                for (int i = 0; i < structs.Count; i++)
                {
                    if (!(structs[i] is MsrStorageServer srv) || srv.IsBeingDestroyed) continue;
                    if (!string.Equals(MsrServerGroups.SanitizeGroupName(srv.GroupName), cleanGroup, StringComparison.OrdinalIgnoreCase)) continue;
                    MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(srv.ReferenceId);
                    if (arr != null &&
                        string.Equals(MsrStorageArrayMath.SanitizePoolName(arr.PoolName), poolKey, StringComparison.OrdinalIgnoreCase) &&
                        MsrStoragePoolService.DoesServerHoldHostedData(srv.ReferenceId, arr))
                    {
                        return true;
                    }
                }
            }
            return false;
        }
    }
}
