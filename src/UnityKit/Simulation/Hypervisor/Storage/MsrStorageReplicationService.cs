using System;
using System.Collections.Generic;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Stage 2 Host-Level Storage Redundancy: ZFS Automated Snapshots &amp; Async Replication (<c>zfs send | zfs receive</c>).
    /// Handles topology validation (cycle/chain blocking, many-to-1 shared backup pools), 1.08x Replica reservation,
    /// scavenger initial seeding, RPO incremental delta streaming + Replica SSD TBW wear, tick-0 breach interception
    /// (<c>AwaitingReplicaFailover</c>), 1-click Failover to Replica (~4.0 s RTO), opt-in Auto-Failover (12 s debounce
    /// gated on Replica online), and local LAN/SAN Restore Primary from Replica.
    /// Zero heap allocations on steady-state 0.5 s ticks.
    /// </summary>
    internal static class MsrStorageReplicationService
    {
        private static readonly List<MsrStorageArrayState> _primaryArraysScratch = new List<MsrStorageArrayState>(16);
        private static readonly List<MsrStorageArrayState> _replicaArraysScratch = new List<MsrStorageArrayState>(16);
        private static readonly List<string> _poolKeysScratch = new List<string>(16);
        private static readonly List<MsrActiveContract> _affectedContractsScratch = new List<MsrActiveContract>(16);
        private static readonly List<MsrVolumeExtent> _rebindPlanScratch = new List<MsrVolumeExtent>(16);
        private static readonly HashSet<long> _primaryRacksScratch = new HashSet<long>();
        private static readonly HashSet<long> _replicaRacksScratch = new HashSet<long>();

        internal static void ResetScratchState()
        {
            _primaryArraysScratch.Clear();
            _replicaArraysScratch.Clear();
            _poolKeysScratch.Clear();
            _affectedContractsScratch.Clear();
            _rebindPlanScratch.Clear();
            _primaryRacksScratch.Clear();
            _replicaRacksScratch.Clear();
        }

        // =====================================================================
        // CONFIGURATION COMMAND (ConfigureReplication)
        // =====================================================================
        public static bool TryConfigureReplication(
            long scopeId,
            string groupName,
            string primaryPoolRaw,
            string targetPoolRaw,
            int rpoSeconds,
            bool autoFailover,
            out string feedback)
        {
            feedback = string.Empty;
            string cleanGroup = MsrServerGroups.SanitizeGroupName(groupName);
            if (string.IsNullOrEmpty(cleanGroup))
            {
                feedback = "Invalid cluster name.";
                return false;
            }

            string primaryKey = MsrStorageArrayMath.SanitizePoolName(primaryPoolRaw);
            string primaryDisp = MsrStorageArrayMath.FormatPoolDisplayName(primaryKey);
            string targetStored = MsrVeClusterConfig.NormalizeReplicaTargetStored(targetPoolRaw);
            int cleanRpo = MsrVeClusterConfig.NormalizeSnapshotRpoSeconds(rpoSeconds);

            MsrVeClusterConfig cfg = MsrHypervisorContext.GetOrCreateClusterConfig(scopeId, cleanGroup);
            if (cfg == null)
            {
                feedback = "Cluster configuration not found.";
                return false;
            }

            // Disabling replication (Off) is always permitted
            if (string.IsNullOrEmpty(targetStored))
            {
                cfg.SetStoragePoolReplicationConfig(primaryKey, string.Empty, cleanRpo, false);
                MsrHypervisorContext.RemoveReplicationState(scopeId, cleanGroup, primaryKey);

                // If contracts were awaiting failover from this pair, unlinking executes the deferred breach cleanly
                ExecuteDeferredBreachesForPool(scopeId, cleanGroup, primaryKey, $"Replica link removed from '{primaryDisp}' before failover");

                MsrHypervisorContext.StateRevision++;
                MsrHypervisorContext.RequestImmediateNetworkSync();
                feedback = $"Disabled ZFS replication on '{primaryDisp}'.";
                return true;
            }

            if (!MsrResearchEngine.IsUnlocked(MsrResearchNodeId.ZfsReplicationT2))
            {
                feedback = "Research 'ZFS Snapshots & Async Replication' (FW T2) first to enable zpool replication.";
                return false;
            }

            string targetKey = MsrStorageArrayMath.SanitizePoolName(targetStored);
            string targetDisp = MsrStorageArrayMath.FormatPoolDisplayName(targetKey);

            // Validate target pool exists (Default always exists; custom pool must exist in cfg or have assigned shelves)
            if (!string.IsNullOrEmpty(targetKey) && cfg.FindStoragePool(targetKey) == null)
            {
                feedback = $"Replica zpool '{targetDisp}' does not exist in cluster '{cleanGroup}'.";
                return false;
            }

            bool targetHasOutbound = cfg.HasOutboundReplication(targetKey);
            bool primaryIsReplicaTarget = cfg.IsPoolReplicaTarget(primaryKey);
            if (!MsrStorageHaMirrorMath.ValidateReplicationPair(
                    primaryKey, targetKey, targetHasOutbound, primaryIsReplicaTarget, out string valErr))
            {
                feedback = valErr;
                return false;
            }

            cfg.GetStoragePoolReplicationConfig(primaryKey, out string prevTarget, out _, out _);
            bool targetChanged = !string.Equals(
                MsrStorageArrayMath.SanitizePoolName(prevTarget), targetKey, StringComparison.OrdinalIgnoreCase);

            cfg.SetStoragePoolReplicationConfig(primaryKey, targetStored, cleanRpo, autoFailover);

            MsrZpoolReplicationState st = MsrHypervisorContext.GetOrCreateReplicationState(scopeId, cleanGroup, primaryKey, targetKey);
            if (st != null && (targetChanged || (!st.HasValidSnapshot && !st.IsSeeding)))
            {
                float primaryLiveTb = ComputePrimaryPoolLiveTbLive(scopeId, cleanGroup, primaryKey);
                float seedTotalGb = primaryLiveTb > 0.01f ? MsrStorageArrayMath.ComputeMoveTotalGb(primaryLiveTb) : 0f;
                st.SeedDoneGb = 0f;
                st.SeedTotalGb = seedTotalGb;
                st.DirtyDeltaGb = 0f;
                st.SecondsSinceLastSnapshot = 0f;
                st.PrimaryOfflineSeconds = 0f;
                st.LastReplRateGBps = 0f;
                st.IsPausedStale = false;
                st.HasValidSnapshot = seedTotalGb <= 0.01f;
            }

            MsrHypervisorContext.StateRevision++;
            MsrHypervisorContext.RequestImmediateNetworkSync();
            string afTag = autoFailover ? " · Auto-Failover ON" : string.Empty;
            feedback = $"ZFS Replication configured: '{primaryDisp}' -> '{targetDisp}' (RPO {cleanRpo}s{afTag}).";
            return true;
        }

        // =====================================================================
        // PASS 1 (DURING RECONCILE): 1.08x REPLICA CAPACITY RESERVATION
        // =====================================================================
        public static void ReserveAllReplicaCapacity(
            List<MsrNetworkBucket> buckets,
            Dictionary<MsrNetworkBucket, List<MsrActiveContract>> contractsByBucket)
        {
            if (buckets == null) return;

            for (int b = 0; b < buckets.Count; b++)
            {
                MsrNetworkBucket net = buckets[b];
                if (net == null) continue;
                contractsByBucket.TryGetValue(net, out var netContracts);

                foreach (string grpName in net.AllGroupNames)
                {
                    MsrVeClusterConfig cfg = MsrHypervisorContext.FindClusterConfig(net.ScopeId, grpName);
                    if (cfg == null) continue;

                    CollectConfiguredPrimaryPools(cfg, _poolKeysScratch);
                    for (int pi = 0; pi < _poolKeysScratch.Count; pi++)
                    {
                        string primaryKey = _poolKeysScratch[pi];
                        cfg.GetStoragePoolReplicationConfig(primaryKey, out string replicaStored, out _, out _);
                        if (string.IsNullOrEmpty(replicaStored)) continue;

                        string replicaKey = MsrStorageArrayMath.SanitizePoolName(replicaStored);
                        MsrZpoolReplicationState st = MsrHypervisorContext.GetOrCreateReplicationState(net.ScopeId, grpName, primaryKey, replicaKey);
                        if (st == null) continue;

                        float primaryLiveTb = ComputePrimaryPoolLiveTbInBucket(net, grpName, primaryKey, netContracts);
                        float reserveTb = primaryLiveTb * MsrStorageHaMirrorMath.ReplicaReservationMult;
                        st.ReservedReplicaTb = reserveTb;

                        if (reserveTb <= 0.001f) continue;

                        CollectPoolArraysInBucket(net, grpName, replicaKey, _replicaArraysScratch, requireHealthy: true, requireUnfenced: false);
                        float sumUsable = 0f;
                        for (int ai = 0; ai < _replicaArraysScratch.Count; ai++)
                            sumUsable += _replicaArraysScratch[ai].UsableTb;
                        if (sumUsable <= 0.001f) continue;

                        float invUsable = 1f / sumUsable;
                        for (int ai = 0; ai < _replicaArraysScratch.Count; ai++)
                        {
                            MsrStorageArrayState rArr = _replicaArraysScratch[ai];
                            float shareTb = reserveTb * (rArr.UsableTb * invUsable);
                            rArr.ReplicaReservedTb += shareTb;
                            rArr.LiveUsedTb += shareTb;
                            rArr.AllocatedTb += shareTb;
                        }
                    }
                }
            }
        }

        // =====================================================================
        // LOGICAL WRITE ACCUMULATION (CALLED FROM MsrDiskWearService, ZERO-GC)
        // =====================================================================
        public static void RecordLogicalPoolWriteGb(long scopeId, string groupName, string poolKey, float logicalWrittenGb)
        {
            if (logicalWrittenGb <= 0.0001f || string.IsNullOrEmpty(groupName)) return;
            MsrZpoolReplicationState st = MsrHypervisorContext.FindReplicationState(scopeId, groupName, poolKey);
            if (st == null) return;
            float dedupMult = MsrResearchEngine.IsUnlocked(MsrResearchNodeId.SanDedupT2) ? 0.88f : 1.0f;
            st.DirtyDeltaGb += logicalWrittenGb * dedupMult;
        }

        // =====================================================================
        // PASS D TICK: SEEDING, INCREMENTAL RPO STREAM, LAN RESTORE & AUTO-FAILOVER
        // =====================================================================
        public static void TickReplicationStreamsAndAutoFailover(
            List<MsrNetworkBucket> buckets,
            Dictionary<MsrNetworkBucket, List<MsrActiveContract>> contractsByBucket,
            float dt)
        {
            if (buckets == null || dt <= 0f) return;

            for (int b = 0; b < buckets.Count; b++)
            {
                MsrNetworkBucket net = buckets[b];
                if (net == null || net.HasPendingBridgeMerge) continue;
                contractsByBucket.TryGetValue(net, out var netContracts);

                // Tick transient 4.0 s Failover cutover timers & local LAN/SAN Replica Restores
                if (netContracts != null)
                {
                    for (int ci = 0; ci < netContracts.Count; ci++)
                    {
                        MsrActiveContract c = netContracts[ci];
                        if (c == null || c.Phase == MsrContractPhase.Completed || c.Phase == MsrContractPhase.Failed) continue;
                        if (c.ReplicaFailoverCutoverRemainingSec > 0f)
                        {
                            c.ReplicaFailoverCutoverRemainingSec = Math.Max(0f, c.ReplicaFailoverCutoverRemainingSec - dt);
                        }
                        if (c.IsReplicaLanRestore && c.Phase == MsrContractPhase.Downloading)
                        {
                            TickContractReplicaLanRestore(net, c, dt);
                        }
                    }
                }

                foreach (string grpName in net.AllGroupNames)
                {
                    MsrVeClusterConfig cfg = MsrHypervisorContext.FindClusterConfig(net.ScopeId, grpName);
                    if (cfg == null) continue;

                    CollectConfiguredPrimaryPools(cfg, _poolKeysScratch);
                    for (int pi = 0; pi < _poolKeysScratch.Count; pi++)
                    {
                        string primaryKey = _poolKeysScratch[pi];
                        cfg.GetStoragePoolReplicationConfig(primaryKey, out string replicaStored, out int rpoSec, out bool autoFailover);
                        if (string.IsNullOrEmpty(replicaStored)) continue;

                        string replicaKey = MsrStorageArrayMath.SanitizePoolName(replicaStored);
                        MsrZpoolReplicationState st = MsrHypervisorContext.GetOrCreateReplicationState(net.ScopeId, grpName, primaryKey, replicaKey);
                        if (st == null) continue;

                        if (st.HasValidSnapshot)
                            st.SecondsSinceLastSnapshot += dt;
                        st.LastReplRateGBps = 0f;

                        CollectPoolArraysInBucket(net, grpName, primaryKey, _primaryArraysScratch, requireHealthy: true, requireUnfenced: false);
                        CollectPoolArraysInBucket(net, grpName, replicaKey, _replicaArraysScratch, requireHealthy: true, requireUnfenced: false);

                        float repUsableTb = 0f, repLiveWithoutThisRsvTb = 0f, repTotalLiveTb = 0f;
                        for (int i = 0; i < _replicaArraysScratch.Count; i++)
                        {
                            MsrStorageArrayState ra = _replicaArraysScratch[i];
                            repUsableTb += ra.UsableTb;
                            repTotalLiveTb += ra.LiveUsedTb;
                        }
                        repLiveWithoutThisRsvTb = Math.Max(0f, repTotalLiveTb - st.ReservedReplicaTb);
                        float primaryLiveTb = ComputePrimaryPoolLiveTbInBucket(net, grpName, primaryKey, netContracts);

                        bool replicaOnline = _replicaArraysScratch.Count > 0 && repUsableTb > 0.01f;
                        float repFill01 = repUsableTb > 0.01f ? (repTotalLiveTb / repUsableTb) : 1f;
                        bool replicaOverFill = !replicaOnline || repFill01 >= MsrStorageHaMirrorMath.ReplicaStaleFillCeilingFrac;
                        bool replicaCanHostPrimary = replicaOnline && (repUsableTb * 0.98f - repLiveWithoutThisRsvTb) >= primaryLiveTb - 0.05f;

                        // Check if Primary has any faulted, awaiting-failover, or unreachable contract extents
                        bool primaryHasFaultOrOffline = DoesPrimaryPoolHaveFaultOrOfflineWorkload(net, grpName, primaryKey, netContracts);

                        // Auto-Failover debounce: ONLY advances while Replica zpool is online, healthy, and has physical room!
                        if (MsrStorageHaMirrorMath.ShouldAdvanceAutoFailover(autoFailover, primaryHasFaultOrOffline, replicaCanHostPrimary) &&
                            MsrStorageHaMirrorMath.CanInterceptStage2DataLoss(st))
                        {
                            st.PrimaryOfflineSeconds += dt;
                            if (st.PrimaryOfflineSeconds >= MsrStorageHaMirrorMath.AutoFailoverDebounceSec)
                            {
                                if (TryFailoverToReplica(net.ScopeId, grpName, primaryKey, out _))
                                    continue;
                            }
                        }
                        else if (!primaryHasFaultOrOffline)
                        {
                            st.PrimaryOfflineSeconds = 0f;
                        }

                        // If Replica is offline/full, mark stale without ever stalling Primary
                        if (replicaOverFill)
                        {
                            st.IsPausedStale = true;
                            continue;
                        }
                        st.IsPausedStale = false;

                        // If Primary has no healthy online shelves right now, cannot stream (preserve existing valid snapshot)
                        if (_primaryArraysScratch.Count == 0)
                            continue;

                        // If Primary has live data and we haven't seeded yet, start seeding automatically
                        if (!st.HasValidSnapshot && !st.IsSeeding)
                        {
                            if (primaryLiveTb > 0.01f)
                            {
                                st.SeedDoneGb = 0f;
                                st.SeedTotalGb = MsrStorageArrayMath.ComputeMoveTotalGb(primaryLiveTb);
                            }
                            else
                            {
                                st.HasValidSnapshot = true;
                                st.SecondsSinceLastSnapshot = 0f;
                                continue;
                            }
                        }

                        bool needsStream = st.IsSeeding ||
                                           (st.HasValidSnapshot && st.SecondsSinceLastSnapshot >= rpoSec && st.DirtyDeltaGb > 0.001f);
                        if (!needsStream)
                            continue;

                        // Compute scavenger-priority I/O headroom (<= 68% foreground knee so VMs see 0 ms queue lag!)
                        float primarySpareGBps = ComputePoolScavengerIoGBps(_primaryArraysScratch);
                        float replicaSpareGBps = ComputePoolScavengerIoGBps(_replicaArraysScratch);
                        float rateGBps = Math.Min(primarySpareGBps, replicaSpareGBps);
                        if (rateGBps <= 0.01f) continue;

                        float crossRackFrac = ComputeCrossRackFraction(net, _primaryArraysScratch, _replicaArraysScratch);
                        if (crossRackFrac > 0.001f)
                        {
                            float lanCapGBps = net.TotalLanFabricGbps / 8f;
                            float freeLanGBps = Math.Max(0.25f, lanCapGBps * 0.85f - net.ActiveLanTrafficGBps);
                            rateGBps = Math.Min(rateGBps, freeLanGBps / crossRackFrac);
                        }
                        if (rateGBps <= 0.01f) continue;

                        float maxTransferGb = rateGBps * dt;
                        float actualGb;
                        if (st.IsSeeding)
                        {
                            float remSeed = Math.Max(0f, st.SeedTotalGb - st.SeedDoneGb);
                            actualGb = Math.Min(maxTransferGb, remSeed);
                            st.SeedDoneGb += actualGb;
                            if (st.SeedDoneGb >= st.SeedTotalGb - 0.01f)
                            {
                                st.SeedDoneGb = st.SeedTotalGb;
                                st.HasValidSnapshot = true;
                                st.SecondsSinceLastSnapshot = 0f;
                                st.DirtyDeltaGb = 0f;
                                MsrHypervisorContext.StateRevision++;
                            }
                        }
                        else
                        {
                            actualGb = Math.Min(maxTransferGb, st.DirtyDeltaGb);
                            st.DirtyDeltaGb = Math.Max(0f, st.DirtyDeltaGb - actualGb);
                            if (st.DirtyDeltaGb <= 0.001f)
                            {
                                st.DirtyDeltaGb = 0f;
                                st.SecondsSinceLastSnapshot = 0f;
                            }
                        }

                        float actualRateGBps = dt > 0.0001f ? (actualGb / dt) : 0f;
                        st.LastReplRateGBps = actualRateGBps;

                        // Primary read I/O (0 TBW wear)
                        DistributePoolIo(_primaryArraysScratch, actualRateGBps, isBackground: true);
                        // Cross-rack LAN traffic
                        if (crossRackFrac > 0.001f)
                        {
                            float lanDelta = actualRateGBps * crossRackFrac;
                            net.ActiveLanTrafficGBps += lanDelta;
                            net.LiveSanReplicationLanGBps += lanDelta;
                        }
                        // Replica write I/O + authentic RAID write-amp SSD wear
                        DistributePoolIoAndWear(_replicaArraysScratch, actualRateGBps, actualGb, isBackground: true);
                    }
                }

                // Deferred breach safety net: if any contract is AwaitingReplicaFailover and its Replica is now gone/expired, execute breach!
                if (netContracts != null)
                {
                    for (int ci = netContracts.Count - 1; ci >= 0; ci--)
                    {
                        MsrActiveContract c = netContracts[ci];
                        if (c == null || !c.AwaitingReplicaFailover) continue;
                        if (c.Phase == MsrContractPhase.Completed || c.Phase == MsrContractPhase.Failed)
                        {
                            c.AwaitingReplicaFailover = false;
                            continue;
                        }
                        string pk = ResolveContractPrimaryPoolKey(c);
                        MsrZpoolReplicationState st = MsrHypervisorContext.FindReplicationState(net.ScopeId, c.GroupName, pk);
                        if (!MsrStorageHaMirrorMath.CanInterceptStage2DataLoss(st))
                        {
                            c.AwaitingReplicaFailover = false;
                            MsrContractBillingService.ApplyStorageDataLossPenalty(
                                c, MsrStorageDataLossCause.VdevFaultInPlace,
                                MsrStorageArrayMath.FormatPoolDisplayName(pk),
                                out bool failed, out _, out _);
                            if (failed)
                            {
                                netContracts.RemoveAt(ci);
                                MsrHypervisorContext.ActiveContracts.Remove(c);
                            }
                        }
                    }
                }
            }
        }

        // =====================================================================
        // TICK-0 BREACH INTERCEPTION (CALLED BEFORE ApplyStorageDataLossPenalty)
        // =====================================================================
        public static bool TryInterceptContractDataLoss(
            MsrActiveContract c,
            long scopeId,
            long faultedStorageRefId,
            MsrStorageDataLossCause cause,
            string hostName)
        {
            if (c == null || c.Phase == MsrContractPhase.Completed || c.Phase == MsrContractPhase.Failed)
                return false;

            string primaryPoolKey = ResolvePoolKeyForContractOrServer(c, faultedStorageRefId);
            long effScope = scopeId > 0L ? scopeId : ResolveScopeForContract(c);
            MsrZpoolReplicationState st = MsrHypervisorContext.FindReplicationState(effScope, c.GroupName, primaryPoolKey);
            if (!MsrStorageHaMirrorMath.CanInterceptStage2DataLoss(st))
                return false;

            // Verify Replica target pool still has at least one non-destroyed shelf (don't intercept if Replica itself is gone)
            if (!DoesPoolHaveAnySurvivingServer(effScope, c.GroupName, st.ReplicaPoolName, excludeRefId: faultedStorageRefId))
                return false;

            c.AwaitingReplicaFailover = true;
            string repDisp = MsrStorageArrayMath.FormatPoolDisplayName(st.ReplicaPoolName);

            if (cause == MsrStorageDataLossCause.StorageHostDismantled)
            {
                // Reckless-pull shock (-10% SLA) while saving the contract from 1.50x catastrophic termination!
                c.SlaHealth = Math.Max(1f, c.SlaHealth - MsrStorageHaMirrorMath.RecklessDismantleShockDip);
                c.HealthNote = $"Primary shelf '{hostName}' dismantled — Replica '{repDisp}' intercepted breach (-10% SLA). Click Failover to Replica!";

                MsrHypervisorContext.GetStoragePoolReplicationConfig(effScope, c.GroupName, primaryPoolKey, out _, out _, out bool autoFailover);
                if (autoFailover)
                {
                    // Immediate auto-promote on dismantle if Auto-Failover is enabled and Replica is online
                    TryFailoverToReplica(effScope, c.GroupName, primaryPoolKey, out _);
                }
            }
            else
            {
                c.HealthNote = $"Primary VDEV fault on '{hostName}' — Replica '{repDisp}' holds snapshot ({st.SecondsSinceLastSnapshot:F0}s old). Failover or Restore!";
            }

            MsrHypervisorContext.StateRevision++;
            MsrHypervisorContext.RequestImmediateNetworkSync();
            return true;
        }

        // =====================================================================
        // 1-CLICK FAILOVER TO REPLICA (~4.0 s RTO + RPO ROLLBACK)
        // =====================================================================
        public static bool TryFailoverToReplica(
            long scopeId,
            string groupName,
            string primaryPoolRaw,
            out string feedback)
        {
            feedback = string.Empty;
            string cleanGroup = MsrServerGroups.SanitizeGroupName(groupName);
            string primaryKey = MsrStorageArrayMath.SanitizePoolName(primaryPoolRaw);
            string primaryDisp = MsrStorageArrayMath.FormatPoolDisplayName(primaryKey);

            MsrVeClusterConfig cfg = MsrHypervisorContext.FindClusterConfig(scopeId, cleanGroup);
            if (cfg == null)
            {
                feedback = $"Cluster '{cleanGroup}' not found.";
                return false;
            }

            cfg.GetStoragePoolReplicationConfig(primaryKey, out string replicaStored, out _, out _);
            if (string.IsNullOrEmpty(replicaStored))
            {
                feedback = $"'{primaryDisp}' has no configured Replica zpool.";
                return false;
            }

            string replicaKey = MsrStorageArrayMath.SanitizePoolName(replicaStored);
            string replicaDisp = MsrStorageArrayMath.FormatPoolDisplayName(replicaKey);
            MsrZpoolReplicationState st = MsrHypervisorContext.FindReplicationState(scopeId, cleanGroup, primaryKey);
            if (!MsrStorageHaMirrorMath.CanInterceptStage2DataLoss(st))
            {
                feedback = $"Replica '{replicaDisp}' does not hold a valid recent snapshot (<= 15m old) yet.";
                return false;
            }

            // Collect healthy online shelves in Replica pool across live racks
            CollectLivePoolArrays(scopeId, cleanGroup, replicaKey, _replicaArraysScratch);
            if (_replicaArraysScratch.Count == 0)
            {
                feedback = $"Cannot failover: Replica zpool '{replicaDisp}' has 0 online healthy VDEV shelves.";
                return false;
            }

            // Step 1: Release snapshot reservation FIRST so snapshot space converts in-place into live ZVOL space
            float releasedRsvTb = st.ReservedReplicaTb;
            if (releasedRsvTb > 0.001f)
            {
                float sumRsv = 0f;
                for (int i = 0; i < _replicaArraysScratch.Count; i++)
                    sumRsv += _replicaArraysScratch[i].ReplicaReservedTb;
                if (sumRsv > 0.001f)
                {
                    float scale = Math.Min(1f, releasedRsvTb / sumRsv);
                    for (int i = 0; i < _replicaArraysScratch.Count; i++)
                    {
                        MsrStorageArrayState ra = _replicaArraysScratch[i];
                        float drop = ra.ReplicaReservedTb * scale;
                        ra.ReplicaReservedTb = Math.Max(0f, ra.ReplicaReservedTb - drop);
                        ra.LiveUsedTb = Math.Max(0f, ra.LiveUsedTb - drop);
                        ra.AllocatedTb = Math.Max(0f, ra.AllocatedTb - drop);
                    }
                }
                st.ReservedReplicaTb = 0f;
            }

            // Collect all contracts belonging to Primary pool in this (scopeId, groupName)
            CollectContractsOnPool(scopeId, cleanGroup, primaryKey, _affectedContractsScratch);
            float totalLiveTb = 0f;
            for (int i = 0; i < _affectedContractsScratch.Count; i++)
                totalLiveTb += _affectedContractsScratch[i].TotalLiveStorageTb;

            float replicaFreePhysTb = 0f;
            for (int i = 0; i < _replicaArraysScratch.Count; i++)
            {
                MsrStorageArrayState ra = _replicaArraysScratch[i];
                replicaFreePhysTb += Math.Max(0f, ra.UsableTb * 0.98f - (ra.LiveUsedTb + ra.PendingIncomingLiveTb));
            }
            if (totalLiveTb > 0.05f && replicaFreePhysTb < totalLiveTb - 0.05f)
            {
                feedback = $"Cannot failover to '{replicaDisp}': needs {MsrHardwareSpecs.FormatStorageTb(totalLiveTb)} physical room, but '{replicaDisp}' only has {MsrHardwareSpecs.FormatStorageTb(replicaFreePhysTb)} free.";
                return false;
            }

            float thinRatio = MsrHypervisorContext.NormalizeSanThinRatio(MsrHypervisorContext.GetGroupSanThinRatio(scopeId, cleanGroup));
            float snapAgeSec = st.SecondsSinceLastSnapshot;
            string replicaPrefStored = string.IsNullOrEmpty(replicaKey) ? "Default" : replicaKey;
            int promotedContracts = 0;

            // Step 2 & 3: Physical-safe elastic rebind onto Replica pool + clear faults + ~4.0 s cutover + RPO rollback
            for (int ci = 0; ci < _affectedContractsScratch.Count; ci++)
            {
                MsrActiveContract c = _affectedContractsScratch[ci];
                c.PreferredStoragePool = replicaPrefStored;
                c.AwaitingReplicaFailover = false;
                c.IsReplicaLanRestore = false;
                c.ReplicaFailoverCutoverRemainingSec = MsrStorageHaMirrorMath.FailoverCutoverRtoSec;

                float needAlloc = Math.Max(0.1f, c.TotalStorageTb);
                float needLive = Math.Max(0.05f, c.TotalLiveStorageTb);
                float estIo = Math.Max(0.25f, c.TotalStorageIoGbps);

                _rebindPlanScratch.Clear();
                bool bound = BindPhysicalSafeElastic(_rebindPlanScratch, _replicaArraysScratch, needAlloc, needLive, estIo, thinRatio, c.Path);
                if (!bound || _rebindPlanScratch.Count == 0)
                    continue;

                c.VolumeExtents.Clear();
                for (int ei = 0; ei < _rebindPlanScratch.Count; ei++)
                {
                    MsrVolumeExtent ext = _rebindPlanScratch[ei];
                    MsrStorageArrayState dstArr = MsrHypervisorContext.GetStorageArrayState(ext.StorageRefId);
                    if (dstArr != null)
                    {
                        float extAlloc = needAlloc * ext.ShareWeight;
                        float extLive = needLive * ext.ShareWeight;
                        ext.BayMask = dstArr.Mode == MsrRaidMode.Jbod
                            ? MsrStorageVolumeScheduler.SelectJbodBayMask(dstArr, Math.Max(extAlloc, extLive), Math.Max(thinRatio, 8.0f))
                            : (byte)0xFF;
                        MsrStorageVolumeScheduler.ReserveExtentCapacity(dstArr, ext.BayMask, extAlloc, extLive, isMoving: false);
                    }
                    c.VolumeExtents.Add(ext);
                }

                // Apply RPO rollback & gentle failover cutover impact
                if (c.Mode == MsrWorkloadMode.BatchJob)
                {
                    c.BatchProgressUnits = MsrStorageHaMirrorMath.ComputeBatchRpoRollbackUnits(
                        c.BatchProgressUnits, c.BatchLastCheckpointUnits, snapAgeSec, c.LiveBatchSpeedRatio, c.BatchTotalUnits);
                }
                else
                {
                    c.SlaHealth = Math.Max(1f, c.SlaHealth - MsrStorageHaMirrorMath.FailoverSlaCutoverDip);
                }

                for (int vi = 0; vi < c.Vms.Count; vi++)
                {
                    MsrVmInstance vm = c.Vms[vi];
                    if (vm.Status == MsrVmStatus.Offline || vm.Status == MsrVmStatus.Degraded)
                        vm.StatusNote = "[ZFS Failover] remounting replica...";
                }
                c.HealthNote = $"[ZFS Failover] Promoted Replica '{replicaDisp}' (~4s RTO, RPO {snapAgeSec:F0}s)";
                promotedContracts++;
            }

            // Rebind R&D scratch extents if R&D was pinned to Primary
            string rdPref = MsrHypervisorContext.GetGroupRdStoragePool(scopeId, cleanGroup);
            if (!string.IsNullOrEmpty(rdPref) &&
                string.Equals(MsrStorageArrayMath.SanitizePoolName(rdPref), primaryKey, StringComparison.OrdinalIgnoreCase))
            {
                MsrHypervisorContext.SetGroupRdStoragePool(scopeId, cleanGroup, replicaPrefStored);
                string scopedKey = MsrHypervisorContext.MakeScopedGroupKey(scopeId, cleanGroup);
                if (!string.IsNullOrEmpty(scopedKey) && MsrHypervisorContext.RdVolumeExtentsByGroup.TryGetValue(scopedKey, out var rlist) && rlist != null)
                    rlist.Clear(); // ReconcileRdVolumes rebinds cleanly onto replicaPrefStored next tick
            }

            // Step 4: Unlink dead Primary -> Replica direction so Replica is now live standalone Primary
            cfg.SetStoragePoolReplicationConfig(primaryKey, string.Empty, 60, false);
            MsrHypervisorContext.RemoveReplicationState(scopeId, cleanGroup, primaryKey);

            MsrHypervisorContext.TickAccumulator = MsrHypervisorContext.TickIntervalSeconds;
            MsrHypervisorContext.StateRevision++;
            MsrHypervisorContext.RequestImmediateNetworkSync();
            feedback = promotedContracts > 0
                ? $"Failover complete: promoted {promotedContracts} contract(s) onto '{replicaDisp}' (~4s RTO, RPO {snapAgeSec:F0}s)."
                : $"Promoted '{replicaDisp}' as standalone Primary zpool.";
            return true;
        }

        // =====================================================================
        // RESTORE PRIMARY FROM REPLICA (LOCAL LAN/SAN SPEED 5-40 GB/s)
        // =====================================================================
        public static bool TryRestorePrimaryFromReplica(
            long scopeId,
            string groupName,
            string primaryPoolRaw,
            out string feedback)
        {
            feedback = string.Empty;
            string cleanGroup = MsrServerGroups.SanitizeGroupName(groupName);
            string primaryKey = MsrStorageArrayMath.SanitizePoolName(primaryPoolRaw);
            string primaryDisp = MsrStorageArrayMath.FormatPoolDisplayName(primaryKey);

            MsrZpoolReplicationState st = MsrHypervisorContext.FindReplicationState(scopeId, cleanGroup, primaryKey);
            if (!MsrStorageHaMirrorMath.CanInterceptStage2DataLoss(st))
            {
                feedback = $"No valid Replica snapshot available to restore '{primaryDisp}'.";
                return false;
            }

            string replicaKey = st.ReplicaPoolName;
            string replicaDisp = MsrStorageArrayMath.FormatPoolDisplayName(replicaKey);
            CollectLivePoolArrays(scopeId, cleanGroup, replicaKey, _replicaArraysScratch);
            if (_replicaArraysScratch.Count == 0)
            {
                feedback = $"Replica '{replicaDisp}' has no online healthy VDEV shelves.";
                return false;
            }

            CollectLivePoolArrays(scopeId, cleanGroup, primaryKey, _primaryArraysScratch);
            if (_primaryArraysScratch.Count == 0)
            {
                feedback = $"Primary '{primaryDisp}' has no online healthy VDEV shelves yet — replace dead SSDs and reinitialize first.";
                return false;
            }

            CollectContractsOnPool(scopeId, cleanGroup, primaryKey, _affectedContractsScratch);
            float thinRatio = MsrHypervisorContext.NormalizeSanThinRatio(MsrHypervisorContext.GetGroupSanThinRatio(scopeId, cleanGroup));
            int restored = 0;

            for (int ci = 0; ci < _affectedContractsScratch.Count; ci++)
            {
                MsrActiveContract c = _affectedContractsScratch[ci];
                if (!c.AwaitingReplicaFailover && !c.HasAnyVolumeNeedingResync)
                    continue;

                float needAlloc = Math.Max(0.1f, c.TotalStorageTb);
                float needLive = Math.Max(0.05f, c.TotalLiveStorageTb);
                float estIo = Math.Max(0.25f, c.TotalStorageIoGbps);

                _rebindPlanScratch.Clear();
                if (!BindPhysicalSafeElastic(_rebindPlanScratch, _primaryArraysScratch, needAlloc, needLive, estIo, thinRatio, c.Path))
                    continue;

                c.VolumeExtents.Clear();
                for (int ei = 0; ei < _rebindPlanScratch.Count; ei++)
                {
                    MsrVolumeExtent ext = _rebindPlanScratch[ei];
                    MsrStorageArrayState dstArr = MsrHypervisorContext.GetStorageArrayState(ext.StorageRefId);
                    if (dstArr != null)
                    {
                        float extAlloc = needAlloc * ext.ShareWeight;
                        float extLive = needLive * ext.ShareWeight;
                        ext.BayMask = dstArr.Mode == MsrRaidMode.Jbod
                            ? MsrStorageVolumeScheduler.SelectJbodBayMask(dstArr, Math.Max(extAlloc, extLive), Math.Max(thinRatio, 8.0f))
                            : (byte)0xFF;
                        MsrStorageVolumeScheduler.ReserveExtentCapacity(dstArr, ext.BayMask, extAlloc, extLive, isMoving: false);
                    }
                    c.VolumeExtents.Add(ext);
                }

                c.AwaitingReplicaFailover = false;
                if (c.Mode == MsrWorkloadMode.BatchJob)
                {
                    c.BatchProgressUnits = MsrStorageHaMirrorMath.ComputeBatchRpoRollbackUnits(
                        c.BatchProgressUnits, c.BatchLastCheckpointUnits, st.SecondsSinceLastSnapshot, c.LiveBatchSpeedRatio, c.BatchTotalUnits);
                }

                float restoreGb = Math.Max(4f, MsrStorageArrayMath.ComputeMoveTotalGb(needLive));
                c.IsReplicaLanRestore = true;
                c.Phase = MsrContractPhase.Downloading;
                c.TransferDoneGb = 0f;
                c.TransferTotalGb = restoreGb;
                c.LastTransferRateGBps = 0f;
                c.TransferBottleneck = $"LAN/SAN restore from '{replicaDisp}'...";
                c.HealthNote = $"Restoring Primary '{primaryDisp}' from Replica '{replicaDisp}' over LAN ({restoreGb:F1} GB)...";
                for (int v = 0; v < c.Vms.Count; v++)
                {
                    c.Vms[v].DownloadTotalGb = 0f;
                    c.Vms[v].DownloadDoneGb = 0f;
                    c.Vms[v].Status = MsrVmStatus.Downloading;
                    c.Vms[v].StatusNote = $"Restoring from '{replicaDisp}' (LAN)";
                }
                restored++;
            }

            if (restored == 0)
            {
                feedback = $"No faulted contracts on '{primaryDisp}' needed restore from '{replicaDisp}'.";
                return false;
            }

            MsrHypervisorContext.TickAccumulator = MsrHypervisorContext.TickIntervalSeconds;
            MsrHypervisorContext.StateRevision++;
            MsrHypervisorContext.RequestImmediateNetworkSync();
            feedback = $"Restoring {restored} contract(s) onto '{primaryDisp}' from Replica '{replicaDisp}' at local LAN/SAN speed.";
            return true;
        }

        private static void TickContractReplicaLanRestore(MsrNetworkBucket net, MsrActiveContract c, float dt)
        {
            string primaryKey = ResolveContractPrimaryPoolKey(c);
            MsrZpoolReplicationState st = MsrHypervisorContext.FindReplicationState(net.ScopeId, c.GroupName, primaryKey);
            if (st == null)
            {
                c.IsReplicaLanRestore = false;
                return;
            }

            CollectPoolArraysInBucket(net, c.GroupName, st.ReplicaPoolName, _replicaArraysScratch, requireHealthy: true, requireUnfenced: false);
            CollectPoolArraysInBucket(net, c.GroupName, primaryKey, _primaryArraysScratch, requireHealthy: true, requireUnfenced: false);
            if (_replicaArraysScratch.Count == 0 || _primaryArraysScratch.Count == 0)
            {
                c.LastTransferRateGBps = 0f;
                c.TransferBottleneck = "Waiting for Primary & Replica online...";
                return;
            }

            float repReadGBps = 0f;
            for (int i = 0; i < _replicaArraysScratch.Count; i++)
                repReadGBps += Math.Max(0.5f, _replicaArraysScratch[i].EffectiveIoGbps * 0.85f);
            float priWriteGBps = 0f;
            for (int i = 0; i < _primaryArraysScratch.Count; i++)
                priWriteGBps += Math.Max(0.5f, _primaryArraysScratch[i].EffectiveIoGbps * 0.85f);

            float lanCapGBps = Math.Max(2.5f, net.TotalLanFabricGbps / 8f);
            float freeLanGBps = Math.Max(1.0f, lanCapGBps - net.ActiveLanTrafficGBps * 0.5f);
            float rateGBps = Math.Min(freeLanGBps, Math.Min(repReadGBps, priWriteGBps));
            float stepGb = rateGBps * dt;

            c.TransferDoneGb = Math.Min(c.TransferTotalGb, c.TransferDoneGb + stepGb);
            c.LastTransferRateGBps = rateGBps;
            c.TransferBottleneck = $"LAN Restore ({rateGBps:F1} GB/s)";

            float crossRackFrac = ComputeCrossRackFraction(net, _replicaArraysScratch, _primaryArraysScratch);
            net.ActiveLanTrafficGBps += rateGBps * Math.Max(0.25f, crossRackFrac);
            net.LiveSanReplicationLanGBps += rateGBps * Math.Max(0.25f, crossRackFrac);
            DistributePoolIo(_replicaArraysScratch, rateGBps, isBackground: false);
            DistributePoolIoAndWear(_primaryArraysScratch, rateGBps, stepGb, isBackground: false);

            if (c.TransferDoneGb >= c.TransferTotalGb - 0.01f)
            {
                c.TransferDoneGb = c.TransferTotalGb;
                c.IsReplicaLanRestore = false;
                c.Phase = MsrContractPhase.Running;
                c.HealthNote = $"Restored from Replica '{MsrStorageArrayMath.FormatPoolDisplayName(st.ReplicaPoolName)}' over LAN";
                for (int v = 0; v < c.Vms.Count; v++)
                {
                    if (c.Vms[v].Status == MsrVmStatus.Downloading)
                    {
                        c.Vms[v].Status = MsrVmStatus.Provisioning;
                        c.Vms[v].LifecycleProgress = 0.5f;
                        c.Vms[v].LifecycleDurationSec = 2.0f;
                        c.Vms[v].StatusNote = "Remounting restored ZVOL...";
                    }
                }
                MsrHypervisorContext.StateRevision++;
            }
        }

        // =====================================================================
        // HELPERS (ZERO-GC IN STEADY TICK)
        // =====================================================================
        private static void CollectConfiguredPrimaryPools(MsrVeClusterConfig cfg, List<string> dst)
        {
            dst.Clear();
            if (!string.IsNullOrEmpty(cfg.DefaultPoolReplicaTarget))
                dst.Add(string.Empty);
            for (int i = 0; i < cfg.StoragePools.Count; i++)
            {
                MsrStoragePoolConfig sp = cfg.StoragePools[i];
                if (sp != null && !string.IsNullOrEmpty(sp.PoolName) && !string.IsNullOrEmpty(sp.ReplicaTargetPoolName))
                    dst.Add(MsrStorageArrayMath.SanitizePoolName(sp.PoolName));
            }
        }

        private static void CollectPoolArraysInBucket(
            MsrNetworkBucket net,
            string grpName,
            string poolKey,
            List<MsrStorageArrayState> dst,
            bool requireHealthy,
            bool requireUnfenced)
        {
            dst.Clear();
            if (net == null || !net.StorageByGroup.TryGetValue(grpName, out var slist) || slist == null)
                return;
            for (int i = 0; i < slist.Count; i++)
            {
                if (!(slist[i] is MsrStorageServer srv) || srv.IsBeingDestroyed) continue;
                if (requireUnfenced && MsrStorageVolumeScheduler.IsStorageFencedForMaintenance(srv.ReferenceId)) continue;
                MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(srv.ReferenceId);
                if (arr == null || !arr.IsOnlineThisTick) continue;
                if (requireHealthy && (arr.Health == MsrArrayHealth.Offline || arr.Health == MsrArrayHealth.Empty || arr.IsVdevFormatInit || arr.UsableTb <= 0.01f))
                    continue;
                if (string.Equals(MsrStorageArrayMath.SanitizePoolName(arr.PoolName), poolKey, StringComparison.OrdinalIgnoreCase))
                    dst.Add(arr);
            }
        }

        private static void CollectLivePoolArrays(long scopeId, string grpName, string poolKey, List<MsrStorageArrayState> dst)
        {
            dst.Clear();
            foreach (MsrRack12U rack in MsrRack12U.ActiveRacks)
            {
                if (rack == null || rack.IsBeingDestroyed || rack.IsCursor || !rack.IsEffectivelyOnline) continue;
                long rScope = MsrHypervisorContext.GetNetworkScopeId(rack.DataCableNetwork, rack);
                if (scopeId > 0L && rScope != scopeId) continue;
                var structs = rack.RailBoard?.Structures;
                if (structs == null) continue;
                for (int i = 0; i < structs.Count; i++)
                {
                    if (!(structs[i] is MsrStorageServer srv) || srv.IsBeingDestroyed) continue;
                    if (MsrStorageVolumeScheduler.IsStorageFencedForMaintenance(srv.ReferenceId)) continue;
                    if (!string.Equals(MsrServerGroups.SanitizeGroupName(srv.GroupName), grpName, StringComparison.OrdinalIgnoreCase)) continue;
                    MsrStorageArrayService.EnsureArrayEvaluatedForCommand(srv);
                    MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(srv.ReferenceId);
                    if (arr != null && arr.Health != MsrArrayHealth.Offline && arr.Health != MsrArrayHealth.Empty && !arr.IsVdevFormatInit && arr.UsableTb > 0.01f &&
                        string.Equals(MsrStorageArrayMath.SanitizePoolName(arr.PoolName), poolKey, StringComparison.OrdinalIgnoreCase))
                    {
                        dst.Add(arr);
                    }
                }
            }
        }

        private static bool DoesPoolHaveAnySurvivingServer(long scopeId, string grpName, string poolKey, long excludeRefId)
        {
            foreach (MsrRack12U rack in MsrRack12U.ActiveRacks)
            {
                if (rack == null || rack.IsBeingDestroyed || rack.IsCursor) continue;
                long rScope = MsrHypervisorContext.GetNetworkScopeId(rack.DataCableNetwork, rack);
                if (scopeId > 0L && rScope != scopeId) continue;
                var structs = rack.RailBoard?.Structures;
                if (structs == null) continue;
                for (int i = 0; i < structs.Count; i++)
                {
                    if (!(structs[i] is MsrStorageServer srv) || srv.IsBeingDestroyed || srv.ReferenceId == excludeRefId) continue;
                    if (!string.Equals(MsrServerGroups.SanitizeGroupName(srv.GroupName), grpName, StringComparison.OrdinalIgnoreCase)) continue;
                    MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(srv.ReferenceId);
                    if (arr != null && arr.Health != MsrArrayHealth.Offline && arr.Health != MsrArrayHealth.Empty &&
                        string.Equals(MsrStorageArrayMath.SanitizePoolName(arr.PoolName), poolKey, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            return false;
        }

        private static float ComputePrimaryPoolLiveTbInBucket(
            MsrNetworkBucket net,
            string grpName,
            string primaryKey,
            List<MsrActiveContract> netContracts)
        {
            float sum = 0f;
            if (netContracts != null)
            {
                for (int ci = 0; ci < netContracts.Count; ci++)
                {
                    MsrActiveContract c = netContracts[ci];
                    if (c == null || c.Phase == MsrContractPhase.Completed || c.Phase == MsrContractPhase.Failed) continue;
                    if (!string.Equals(c.GroupName, grpName, StringComparison.OrdinalIgnoreCase)) continue;
                    sum += ComputeContractLiveTbOnPool(c, primaryKey);
                }
            }

            string scopedKey = MsrHypervisorContext.MakeScopedGroupKey(net.ScopeId, grpName);
            float rdTb = MsrResearchEngine.GetGroupRdStorageUsedTb(net.ScopeId, grpName);
            if (rdTb > 0.01f && !string.IsNullOrEmpty(scopedKey) &&
                MsrHypervisorContext.RdVolumeExtentsByGroup.TryGetValue(scopedKey, out var rlist) && rlist != null)
            {
                for (int ei = 0; ei < rlist.Count; ei++)
                {
                    MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(rlist[ei].StorageRefId);
                    if (arr != null && string.Equals(MsrStorageArrayMath.SanitizePoolName(arr.PoolName), primaryKey, StringComparison.OrdinalIgnoreCase))
                        sum += rdTb * rlist[ei].ShareWeight;
                }
            }
            return sum;
        }

        private static float ComputePrimaryPoolLiveTbLive(long scopeId, string grpName, string primaryKey)
        {
            float sum = 0f;
            for (int ci = 0; ci < MsrHypervisorContext.ActiveContracts.Count; ci++)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[ci];
                if (c == null || c.Phase == MsrContractPhase.Completed || c.Phase == MsrContractPhase.Failed) continue;
                if (!string.Equals(c.GroupName, grpName, StringComparison.OrdinalIgnoreCase)) continue;
                if (scopeId > 0L && ResolveScopeForContract(c) != scopeId) continue;
                sum += ComputeContractLiveTbOnPool(c, primaryKey);
            }
            return sum;
        }

        private static float ComputeContractLiveTbOnPool(MsrActiveContract c, string poolKey)
        {
            if (c.VolumeExtents.Count == 0)
            {
                if (!string.IsNullOrEmpty(c.PreferredStoragePool) &&
                    string.Equals(MsrStorageArrayMath.SanitizePoolName(c.PreferredStoragePool), poolKey, StringComparison.OrdinalIgnoreCase))
                    return c.TotalLiveStorageTb;
                return 0f;
            }
            float w = 0f;
            for (int ei = 0; ei < c.VolumeExtents.Count; ei++)
            {
                MsrVolumeExtent ext = c.VolumeExtents[ei];
                MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(ext.StorageRefId);
                string extPool = arr != null
                    ? MsrStorageArrayMath.SanitizePoolName(arr.PoolName)
                    : MsrStorageArrayMath.SanitizePoolName(c.PreferredStoragePool);
                if (string.Equals(extPool, poolKey, StringComparison.OrdinalIgnoreCase))
                    w += ext.ShareWeight;
            }
            return c.TotalLiveStorageTb * Math.Min(1f, w);
        }

        private static bool DoesPrimaryPoolHaveFaultOrOfflineWorkload(
            MsrNetworkBucket net,
            string grpName,
            string primaryKey,
            List<MsrActiveContract> netContracts)
        {
            if (netContracts == null) return false;
            for (int ci = 0; ci < netContracts.Count; ci++)
            {
                MsrActiveContract c = netContracts[ci];
                if (c == null || c.Phase == MsrContractPhase.Completed || c.Phase == MsrContractPhase.Failed) continue;
                if (!string.Equals(c.GroupName, grpName, StringComparison.OrdinalIgnoreCase)) continue;

                bool touchesPrimary = !string.IsNullOrEmpty(c.PreferredStoragePool) &&
                                      string.Equals(MsrStorageArrayMath.SanitizePoolName(c.PreferredStoragePool), primaryKey, StringComparison.OrdinalIgnoreCase);
                bool hasIssue = c.AwaitingReplicaFailover;

                for (int ei = 0; ei < c.VolumeExtents.Count; ei++)
                {
                    MsrVolumeExtent ext = c.VolumeExtents[ei];
                    MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(ext.StorageRefId);
                    string extPool = arr != null ? MsrStorageArrayMath.SanitizePoolName(arr.PoolName) : MsrStorageArrayMath.SanitizePoolName(c.PreferredStoragePool);
                    if (!string.Equals(extPool, primaryKey, StringComparison.OrdinalIgnoreCase)) continue;
                    touchesPrimary = true;
                    if (ext.NeedsResync ||
                        !MsrStorageVolumeScheduler.IsStorageReachableInGroup(net, grpName, ext.StorageRefId, out MsrStorageArrayState liveArr) ||
                        liveArr.Health == MsrArrayHealth.Offline)
                    {
                        hasIssue = true;
                    }
                }

                if (touchesPrimary && hasIssue)
                    return true;
            }
            return false;
        }

        private static void CollectContractsOnPool(long scopeId, string grpName, string poolKey, List<MsrActiveContract> dst)
        {
            dst.Clear();
            for (int ci = 0; ci < MsrHypervisorContext.ActiveContracts.Count; ci++)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[ci];
                if (c == null || c.Phase == MsrContractPhase.Completed || c.Phase == MsrContractPhase.Failed) continue;
                if (!string.Equals(MsrServerGroups.SanitizeGroupName(c.GroupName), grpName, StringComparison.OrdinalIgnoreCase)) continue;
                if (scopeId > 0L)
                {
                    long cScope = ResolveScopeForContract(c);
                    if (cScope > 0L && cScope != scopeId) continue;
                }

                bool touches = !string.IsNullOrEmpty(c.PreferredStoragePool) &&
                               string.Equals(MsrStorageArrayMath.SanitizePoolName(c.PreferredStoragePool), poolKey, StringComparison.OrdinalIgnoreCase);
                if (!touches)
                {
                    for (int ei = 0; ei < c.VolumeExtents.Count; ei++)
                    {
                        MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(c.VolumeExtents[ei].StorageRefId);
                        if (arr != null && string.Equals(MsrStorageArrayMath.SanitizePoolName(arr.PoolName), poolKey, StringComparison.OrdinalIgnoreCase))
                        {
                            touches = true;
                            break;
                        }
                    }
                }
                if (touches) dst.Add(c);
            }
        }

        private static bool BindPhysicalSafeElastic(
            List<MsrVolumeExtent> dst,
            List<MsrStorageArrayState> poolArrays,
            float needAlloc,
            float needLive,
            float estIo,
            float thinRatio,
            MsrHostingPathKind path)
        {
            dst.Clear();
            if (MsrStoragePlacementMath.BindExtentsForPoolPolicy(
                    dst, poolArrays, MsrPlacementPolicy.Balanced, needAlloc, needLive, estIo, thinRatio, path, preferJbodForRd: false) &&
                dst.Count > 0)
            {
                return true;
            }

            // Physical-safe elastic fallback matching MsrStoragePoolMigrationService (never fails failover on 2:1/3:1 thin quota math!)
            dst.Clear();
            if (MsrStoragePlacementMath.BindExtentsForPoolPolicy(
                    dst, poolArrays, MsrPlacementPolicy.Balanced, needAlloc, needLive, estIo, Math.Max(thinRatio, 8.0f), path, preferJbodForRd: false) &&
                dst.Count > 0)
            {
                return true;
            }

            dst.Clear();
            float sumFreePhys = 0f;
            for (int i = 0; i < poolArrays.Count; i++)
            {
                MsrStorageArrayState a = poolArrays[i];
                if (a == null || a.Health == MsrArrayHealth.Offline) continue;
                sumFreePhys += Math.Max(0f, a.UsableTb * 0.98f - (a.LiveUsedTb + a.PendingIncomingLiveTb));
            }
            if (sumFreePhys <= 0.05f) return false;

            for (int i = 0; i < poolArrays.Count; i++)
            {
                MsrStorageArrayState a = poolArrays[i];
                if (a == null || a.Health == MsrArrayHealth.Offline) continue;
                float freeP = Math.Max(0f, a.UsableTb * 0.98f - (a.LiveUsedTb + a.PendingIncomingLiveTb));
                if (freeP <= 0.05f) continue;
                dst.Add(new MsrVolumeExtent
                {
                    StorageRefId = a.StorageRefId,
                    BayMask = 0xFF,
                    ShareWeight = freeP / sumFreePhys
                });
            }
            MsrStorageVolumeScheduler.NormalizeShareWeights(dst);
            return dst.Count > 0;
        }

        private static void ExecuteDeferredBreachesForPool(long scopeId, string grpName, string poolKey, string reasonHost)
        {
            for (int ci = MsrHypervisorContext.ActiveContracts.Count - 1; ci >= 0; ci--)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[ci];
                if (c == null || !c.AwaitingReplicaFailover) continue;
                if (!string.Equals(MsrServerGroups.SanitizeGroupName(c.GroupName), grpName, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.Equals(ResolveContractPrimaryPoolKey(c), poolKey, StringComparison.OrdinalIgnoreCase)) continue;

                c.AwaitingReplicaFailover = false;
                MsrContractBillingService.ApplyStorageDataLossPenalty(
                    c, MsrStorageDataLossCause.VdevFaultInPlace, reasonHost, out bool failed, out _, out _);
                if (failed)
                    MsrHypervisorContext.ActiveContracts.RemoveAt(ci);
            }
        }

        private static float ComputePoolScavengerIoGBps(List<MsrStorageArrayState> arrays)
        {
            float sum = 0f;
            for (int i = 0; i < arrays.Count; i++)
            {
                MsrStorageArrayState a = arrays[i];
                float fg = Math.Max(0f, a.LiveIoGbps - a.BackgroundMoveIoGbps);
                float safeCeiling = a.EffectiveIoGbps * 0.68f; // Matches MsrStorageMigrationService 0 ms foreground knee
                float spare = Math.Max(0f, safeCeiling - fg - a.BackgroundMoveIoGbps);
                sum += spare;
            }
            return sum;
        }

        private static float ComputeCrossRackFraction(
            MsrNetworkBucket net,
            List<MsrStorageArrayState> srcArrays,
            List<MsrStorageArrayState> dstArrays)
        {
            if (net == null || srcArrays.Count == 0 || dstArrays.Count == 0) return 0f;
            _primaryRacksScratch.Clear();
            _replicaRacksScratch.Clear();
            for (int i = 0; i < srcArrays.Count; i++)
            {
                if (net.StorageFaultDomains.TryGetValue(srcArrays[i].StorageRefId, out var dom) && dom.RackRefId != 0L)
                    _primaryRacksScratch.Add(dom.RackRefId);
            }
            int crossDst = 0;
            for (int i = 0; i < dstArrays.Count; i++)
            {
                if (net.StorageFaultDomains.TryGetValue(dstArrays[i].StorageRefId, out var dom) && dom.RackRefId != 0L)
                {
                    if (_primaryRacksScratch.Count == 0 || !_primaryRacksScratch.Contains(dom.RackRefId) || _primaryRacksScratch.Count > 1)
                        crossDst++;
                }
            }
            return dstArrays.Count > 0 ? ((float)crossDst / dstArrays.Count) : 0f;
        }

        private static void DistributePoolIo(List<MsrStorageArrayState> arrays, float totalRateGBps, bool isBackground)
        {
            if (arrays.Count == 0 || totalRateGBps <= 0.0001f) return;
            float inv = 1f / arrays.Count;
            float per = totalRateGBps * inv;
            for (int i = 0; i < arrays.Count; i++)
            {
                arrays[i].MoveIoGbps += per;
                arrays[i].LiveIoGbps += per;
                if (isBackground)
                    arrays[i].BackgroundMoveIoGbps += per;
            }
        }

        private static void DistributePoolIoAndWear(List<MsrStorageArrayState> arrays, float totalRateGBps, float totalWrittenGb, bool isBackground)
        {
            if (arrays.Count == 0) return;
            float inv = 1f / arrays.Count;
            float perRate = totalRateGBps * inv;
            float perGb = totalWrittenGb * inv;
            for (int i = 0; i < arrays.Count; i++)
            {
                MsrStorageArrayState a = arrays[i];
                a.MoveIoGbps += perRate;
                a.LiveIoGbps += perRate;
                if (isBackground)
                    a.BackgroundMoveIoGbps += perRate;
                if (perGb > 0.0001f)
                    MsrStorageTopologyMath.AccumulateWriteGb(a, 0xFF, perGb, allowWriteAmp: true);
            }
        }

        internal static string ResolvePoolKeyForContractOrServer(MsrActiveContract c, long storageRefId)
        {
            MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(storageRefId);
            if (arr != null)
                return MsrStorageArrayMath.SanitizePoolName(arr.PoolName);
            return ResolveContractPrimaryPoolKey(c);
        }

        internal static string ResolveContractPrimaryPoolKey(MsrActiveContract c)
        {
            if (c == null) return string.Empty;
            if (!string.IsNullOrWhiteSpace(c.PreferredStoragePool))
                return MsrStorageArrayMath.SanitizePoolName(c.PreferredStoragePool);
            for (int i = 0; i < c.VolumeExtents.Count; i++)
            {
                MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(c.VolumeExtents[i].StorageRefId);
                if (arr != null)
                    return MsrStorageArrayMath.SanitizePoolName(arr.PoolName);
            }
            return string.Empty;
        }

        private static long ResolveScopeForContract(MsrActiveContract c)
        {
            if (c == null) return 0L;
            var buckets = MsrHypervisorNetworkTopology.LastBuckets;
            if (buckets != null)
            {
                MsrNetworkBucket match = MsrHypervisorNetworkTopology.FindBucketForContract(buckets, c);
                if (match != null && match.ScopeId > 0L)
                    return match.ScopeId;
            }
            return c.AnchorRackRefId;
        }
    }
}
