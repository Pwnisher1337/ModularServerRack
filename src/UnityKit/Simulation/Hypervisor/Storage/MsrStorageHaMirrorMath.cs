using System;
using System.Collections.Generic;

namespace ModularServerRack.Simulation
{
    public enum MsrHaFaultDomainStatus : byte
    {
        SingleHost         = 0,
        UnderReplicated    = 1,
        SingleRackRisk     = 2,
        PartialSharedPower = 3,
        Protected          = 4
    }

    /// <summary>
    /// Pure-C# (System only, compiled directly into SimBench) mathematical solver for:
    ///   - Stage 2: ZFS replication topology validation, tick-0 breach interception, RPO rollback, and Auto-Failover guards
    ///   - Stage 3: Disjoint-host RF=2/RF=3 water-filling capacity, Rack/Power fault-domain scoring &amp; placement,
    ///              SyncHealthy same-tick promotion &amp; stale-copy rejection, and East-West synchronous LAN delay.
    /// Zero heap allocations in steady-state calls.
    /// </summary>
    public static class MsrStorageHaMirrorMath
    {
        // Stage 2 constants
        public const float MaxSalvageSnapAgeSec        = 900f;  // 15 min max snapshot age to intercept catastrophic breach
        public const float ReplicaReservationMult      = 1.08f; // Primary live TB + 8% snapshot delta buffer
        public const float AutoFailoverDebounceSec     = 12.0f; // 12 s fault debounce (15 s total with 3 s rack PSU hold-up)
        public const float FailoverCutoverRtoSec       = 4.0f;  // ~4 s remount RTO on Failover to Replica
        public const float FailoverSlaCutoverDip       = 4.0f;  // Mild -4% SLA dip on clean replica failover (vs -35% + breach)
        public const float RecklessDismantleShockDip   = 10.0f; // -10% SLA reckless-pull shock when Stage 2 saves contracts
        public const float ReplicaStaleFillCeilingFrac = 0.95f; // Pause async replication when Replica >= 95% full

        // Stage 3 constants
        public const float HaOutageGraceSec            = 30.0f; // Fast rejoin window before cross-peer auto re-replication
        public const float HaLanLatencyThresholdFrac   = 0.90f; // Cross-rack sync LAN saturation knee
        public const float HaLanLatencyMaxDelayMs      = 28.0f; // Max sync replication latency penalty
        public const float SyncDirtyEpsilonGb          = 0.001f;

        // =====================================================================
        // STAGE 2: REPLICATION TOPOLOGY, INTERCEPTION & AUTO-FAILOVER MATH
        // =====================================================================
        public static bool ValidateReplicationPair(
            string primaryPoolKey,
            string targetPoolKey,
            bool targetHasOutboundReplication,
            bool primaryIsReplicaTargetOfAnother,
            out string reason)
        {
            string pKey = MsrStorageArrayMath.SanitizePoolName(primaryPoolKey);
            string tKey = MsrStorageArrayMath.SanitizePoolName(targetPoolKey);

            if (string.Equals(pKey, tKey, StringComparison.OrdinalIgnoreCase))
            {
                reason = "Primary and Replica cannot be the same zpool.";
                return false;
            }
            if (targetHasOutboundReplication)
            {
                reason = $"Target '{MsrStorageArrayMath.FormatPoolDisplayName(tKey)}' is already replicating outbound (replication chains/cycles are blocked).";
                return false;
            }
            if (primaryIsReplicaTargetOfAnother)
            {
                reason = $"'{MsrStorageArrayMath.FormatPoolDisplayName(pKey)}' is currently a Replica target for another zpool and cannot replicate outbound.";
                return false;
            }

            reason = string.Empty;
            return true;
        }

        public static bool CanInterceptStage2DataLoss(MsrZpoolReplicationState replState)
        {
            return replState != null &&
                   replState.HasValidSnapshot &&
                   replState.SecondsSinceLastSnapshot <= MaxSalvageSnapAgeSec;
        }

        public static bool ShouldAdvanceAutoFailover(
            bool autoFailoverEnabled,
            bool primaryHasFaultOrOffline,
            bool replicaOnlineHealthyWithRoom)
        {
            return autoFailoverEnabled && primaryHasFaultOrOffline && replicaOnlineHealthyWithRoom;
        }

        public static float ComputeBatchRpoRollbackUnits(
            float currentProgressUnits,
            float lastCheckpointUnits,
            float secondsSinceLastSnapshot,
            float liveBatchSpeedRatio,
            float batchTotalUnits,
            float nominalBatchSeconds = 180f)
        {
            float clampedCur = Math.Max(0f, currentProgressUnits);
            float clampedCkpt = Math.Min(clampedCur, Math.Max(0f, lastCheckpointUnits));
            float aboveCkpt = Math.Max(0f, clampedCur - clampedCkpt);
            if (aboveCkpt <= 0.0001f || secondsSinceLastSnapshot <= 0.01f)
                return clampedCur;

            // BatchProgressUnits advances at 1.0 WU/s * LiveBatchSpeedRatio (MsrWorkloadSlaEvaluator).
            // During AwaitingReplicaFailover LiveBatchSpeedRatio is 0, so fall back to 1.0 WU/s nominal speed.
            float unitsPerSec = liveBatchSpeedRatio > 0.05f ? liveBatchSpeedRatio : 1.0f;
            float rollback = Math.Min(aboveCkpt, Math.Max(0f, secondsSinceLastSnapshot) * unitsPerSec);
            return Math.Max(clampedCkpt, clampedCur - rollback);
        }

        // =====================================================================
        // STAGE 3: REDUNDANCY MODES & DISJOINT-HOST CAPACITY BOUND
        // =====================================================================
        public static int GetReplicationFactor(MsrStoragePoolRedundancyMode mode)
        {
            switch (mode)
            {
                case MsrStoragePoolRedundancyMode.HaMirrorRf2: return 2;
                case MsrStoragePoolRedundancyMode.HaQuorumRf3: return 3;
                default:                                       return 1;
            }
        }

        public static string FormatRedundancyModeShort(MsrStoragePoolRedundancyMode mode)
        {
            switch (mode)
            {
                case MsrStoragePoolRedundancyMode.HaMirrorRf2: return "HA Mirror RF=2";
                case MsrStoragePoolRedundancyMode.HaQuorumRf3: return "HA Quorum RF=3";
                default:                                       return "Single-Host";
            }
        }

        public static string FormatRedundancyModeCompact(MsrStoragePoolRedundancyMode mode)
        {
            switch (mode)
            {
                case MsrStoragePoolRedundancyMode.HaMirrorRf2: return "RF=2";
                case MsrStoragePoolRedundancyMode.HaQuorumRf3: return "RF=3";
                default:                                       return "1x";
            }
        }

        /// <summary>
        /// Exact water-filling disjoint-host usable capacity bound for RF=1 / RF=2 / RF=3:
        ///   - RF=1: sumTb
        ///   - RF=2: min(sumTb * 0.5, sumTb - max1)
        ///   - RF=3: min(sumTb / 3, (sumTb - max1) * 0.5, sumTb - max1 - max2)
        /// Guarantees asymmetrical shelf pairings (e.g. 224 TB + 28 TB -> 28 TB) never overestimate mirrorable space.
        /// </summary>
        public static float ComputePoolEffectiveUsableTb(
            float sumTb,
            float max1Tb,
            float max2Tb,
            int shelfCount,
            MsrStoragePoolRedundancyMode mode)
        {
            if (sumTb <= 0.0001f || shelfCount <= 0) return 0f;
            switch (mode)
            {
                case MsrStoragePoolRedundancyMode.HaMirrorRf2:
                {
                    if (shelfCount < 2) return 0f;
                    float a = sumTb * 0.5f;
                    float b = Math.Max(0f, sumTb - max1Tb);
                    return Math.Min(a, b);
                }
                case MsrStoragePoolRedundancyMode.HaQuorumRf3:
                {
                    if (shelfCount < 3) return 0f;
                    float a = sumTb / 3f;
                    float b = Math.Max(0f, sumTb - max1Tb) * 0.5f;
                    float c = Math.Max(0f, sumTb - max1Tb - max2Tb);
                    return Math.Min(a, Math.Min(b, c));
                }
                default:
                    return sumTb;
            }
        }

        public static float ComputePoolEffectiveUsableTb(IReadOnlyList<float> shelfUsableTbs, MsrStoragePoolRedundancyMode mode)
        {
            if (shelfUsableTbs == null || shelfUsableTbs.Count == 0) return 0f;
            float sum = 0f, max1 = 0f, max2 = 0f;
            int cnt = 0;
            for (int i = 0; i < shelfUsableTbs.Count; i++)
            {
                float tb = shelfUsableTbs[i];
                if (tb <= 0.0001f) continue;
                cnt++;
                sum += tb;
                if (tb >= max1)
                {
                    max2 = max1;
                    max1 = tb;
                }
                else if (tb > max2)
                {
                    max2 = tb;
                }
            }
            return ComputePoolEffectiveUsableTb(sum, max1, max2, cnt, mode);
        }

        public static float ComputePoolEffectiveUsableTb(List<MsrStorageArrayState> poolArrays, MsrStoragePoolRedundancyMode mode)
        {
            if (poolArrays == null || poolArrays.Count == 0) return 0f;
            float sum = 0f, max1 = 0f, max2 = 0f;
            int cnt = 0;
            for (int i = 0; i < poolArrays.Count; i++)
            {
                MsrStorageArrayState a = poolArrays[i];
                if (a == null || a.Health == MsrArrayHealth.Offline || a.Health == MsrArrayHealth.Empty || a.UsableTb <= 0.0001f)
                    continue;
                float tb = a.UsableTb;
                cnt++;
                sum += tb;
                if (tb >= max1)
                {
                    max2 = max1;
                    max1 = tb;
                }
                else if (tb > max2)
                {
                    max2 = tb;
                }
            }
            return ComputePoolEffectiveUsableTb(sum, max1, max2, cnt, mode);
        }

        public static float ComputeStrandedAsymmetryTb(
            float sumTb,
            float max1Tb,
            float max2Tb,
            int shelfCount,
            MsrStoragePoolRedundancyMode mode)
        {
            int rf = GetReplicationFactor(mode);
            if (rf <= 1 || shelfCount < rf) return 0f;
            float ideal = sumTb / rf;
            float actual = ComputePoolEffectiveUsableTb(sumTb, max1Tb, max2Tb, shelfCount, mode);
            return Math.Max(0f, ideal - actual);
        }

        // =====================================================================
        // STAGE 3: FAULT-DOMAIN SCORING, EVALUATION & PEER SELECTION
        // =====================================================================
        public static float ScoreFaultDomainCandidate(
            MsrStorageFaultDomain candidate,
            MsrStorageFaultDomain existing1,
            bool hasExisting1,
            MsrStorageFaultDomain existing2,
            bool hasExisting2)
        {
            float score = 0f;

            // Strong preference #1: Distinct wired Stationeers CableNetwork power bus (PWR-A vs PWR-B vs PWR-C)
            if (candidate.PowerFeedIndex > 0)
            {
                bool dupPower = (hasExisting1 && existing1.PowerFeedIndex == candidate.PowerFeedIndex) ||
                                (hasExisting2 && existing2.PowerFeedIndex == candidate.PowerFeedIndex);
                score += dupPower ? 0f : 1000f;
            }
            else
            {
                // Unwired racks (PowerFeedIndex == 0) NEVER earn power-diversity credit
                score -= 200f;
            }

            // Strong preference #2: Distinct physical 12U Rack
            if (candidate.RackRefId != 0L)
            {
                bool dupRack = (hasExisting1 && existing1.RackRefId == candidate.RackRefId) ||
                               (hasExisting2 && existing2.RackRefId == candidate.RackRefId);
                score += dupRack ? 0f : 400f;
            }

            return score;
        }

        public static MsrHaFaultDomainStatus EvaluatePoolFaultDomainStatus(
            MsrStoragePoolRedundancyMode mode,
            int activeShelfCount,
            int distinctRackCount,
            int distinctWiredPowerFeeds,
            int unwiredShelfCount)
        {
            int rf = GetReplicationFactor(mode);
            if (rf <= 1) return MsrHaFaultDomainStatus.SingleHost;
            if (activeShelfCount < rf) return MsrHaFaultDomainStatus.UnderReplicated;
            if (distinctRackCount < 2) return MsrHaFaultDomainStatus.SingleRackRisk;
            if (distinctWiredPowerFeeds >= rf && distinctRackCount >= rf)
                return MsrHaFaultDomainStatus.Protected;
            if (distinctWiredPowerFeeds >= 2 && distinctRackCount >= 2 && rf == 2)
                return MsrHaFaultDomainStatus.Protected;
            return MsrHaFaultDomainStatus.PartialSharedPower;
        }

        /// <summary>
        /// Selects the best distinct replica shelf from <paramref name="poolArrays"/> for an extent,
        /// strictly forbidding <paramref name="excludeRef1"/> and <paramref name="excludeRef2"/>,
        /// and prioritizing distinct PowerFeedIndex, then distinct RackRefId, then free physical headroom.
        /// </summary>
        public static MsrStorageArrayState PickBestReplicaPeer(
            List<MsrStorageArrayState> poolArrays,
            Dictionary<long, MsrStorageFaultDomain> faultDomains,
            long excludeRef1,
            long excludeRef2,
            float needLiveTb,
            Func<long, bool> isFenced = null,
            long excludeRef3 = 0L)
        {
            if (poolArrays == null || poolArrays.Count == 0) return null;

            MsrStorageFaultDomain dom1 = default;
            bool hasDom1 = excludeRef1 != 0L && faultDomains != null && faultDomains.TryGetValue(excludeRef1, out dom1);
            MsrStorageFaultDomain dom2 = default;
            bool hasDom2 = excludeRef2 != 0L && faultDomains != null && faultDomains.TryGetValue(excludeRef2, out dom2);

            MsrStorageArrayState best = null;
            float bestScore = float.MinValue;
            MsrStorageArrayState fallback = null;
            float fallbackFree = 0.05f; // Never bind a new replica onto a 100%-full shelf!

            for (int i = 0; i < poolArrays.Count; i++)
            {
                MsrStorageArrayState cand = poolArrays[i];
                if (cand == null || cand.StorageRefId == 0L) continue;
                if (cand.StorageRefId == excludeRef1 || cand.StorageRefId == excludeRef2 ||
                    (excludeRef3 != 0L && cand.StorageRefId == excludeRef3))
                    continue;
                if (cand.Health == MsrArrayHealth.Offline || cand.Health == MsrArrayHealth.Empty || cand.UsableTb <= 0.01f) continue;
                if (isFenced != null && isFenced(cand.StorageRefId)) continue;

                float freePhys = Math.Max(0f, cand.UsableTb * 0.96f - (cand.LiveUsedTb + cand.PendingIncomingLiveTb));
                if (!cand.IsSanFull && freePhys > fallbackFree)
                {
                    fallbackFree = freePhys;
                    fallback = cand;
                }
                if (needLiveTb > 0.01f && freePhys < needLiveTb - 0.02f)
                    continue;

                MsrStorageFaultDomain candDom = faultDomains != null && faultDomains.TryGetValue(cand.StorageRefId, out MsrStorageFaultDomain d)
                    ? d
                    : default;
                float domScore = ScoreFaultDomainCandidate(candDom, dom1, hasDom1, dom2, hasDom2);
                float headroomScore = cand.UsableTb > 0.01f ? (freePhys / cand.UsableTb) * 100f : 0f;
                float totalScore = domScore + headroomScore + Math.Min(40f, freePhys * 0.2f);
                if (totalScore > bestScore)
                {
                    bestScore = totalScore;
                    best = cand;
                }
            }

            return best ?? fallback;
        }

        // =====================================================================
        // STAGE 3: SYNC-HEALTHY PROMOTION, STALE-COPY GUARD & LAN LATENCY
        // =====================================================================
        public static bool IsCopySlotHardwareHealthy(MsrStorageArrayState arr, byte bayMask)
        {
            if (arr == null || !arr.IsOnlineThisTick) return false;
            if (arr.Health == MsrArrayHealth.Offline || arr.Health == MsrArrayHealth.Empty || arr.UsableTb <= 0.01f)
                return false;
            if (arr.Mode != MsrRaidMode.Jbod)
                return true;

            byte activeJbodMask = MsrStorageTopologyMath.GetActiveMemberBayMask(arr);
            if (activeJbodMask == 0 || (bayMask & activeJbodMask) == 0)
                return false;

            for (int b = 0; b < 8; b++)
            {
                if ((bayMask & (1 << b)) == 0) continue;
                MsrBayRole role = arr.BayRoles[b];
                if (role == MsrBayRole.Failed || role == MsrBayRole.Empty || role == MsrBayRole.EvictedFailed)
                    return false;
            }
            return true;
        }

        public static bool IsCopySlotSyncHealthy(bool hardwareHealthy, float dirtyGb)
        {
            return hardwareHealthy && dirtyGb <= SyncDirtyEpsilonGb;
        }

        /// <summary>
        /// Evaluates Primary, Replica1, and Replica2 hardware + SyncHealthy state.
        /// If Primary is NOT SyncHealthy, promotes the first SyncHealthy replica in-place (0.0 s outage!).
        /// If NO copy is SyncHealthy (including sequential-flap stale copies with DirtyGb &gt; 0), returns false
        /// so the extent pauses cleanly without ever serving stale blocks.
        /// </summary>
        public static bool EvaluateAndPromoteSyncHealthyCopy(
            MsrVolumeExtent ext,
            bool primaryHwOk,
            bool rep1HwOk,
            bool rep2HwOk,
            out bool promoted)
        {
            promoted = false;
            if (ext == null) return false;

            bool hasRep1 = ext.Replica1StorageRefId != 0L;
            bool hasRep2 = ext.Replica2StorageRefId != 0L;

            byte flags = (byte)(ext.ReplicaFlags & MsrVolumeExtent.FlagHealing);
            if (primaryHwOk) flags |= MsrVolumeExtent.FlagPrimaryHwOk;
            if (hasRep1 && rep1HwOk) flags |= MsrVolumeExtent.FlagReplica1HwOk;
            if (hasRep2 && rep2HwOk) flags |= MsrVolumeExtent.FlagReplica2HwOk;
            ext.ReplicaFlags = flags;

            if (IsCopySlotSyncHealthy(primaryHwOk, ext.PrimaryDirtyGb))
                return true;

            if (hasRep1 && IsCopySlotSyncHealthy(rep1HwOk, ext.Replica1DirtyGb))
            {
                SwapPrimaryWithReplica1(ext);
                bool newP = rep1HwOk;
                bool newR1 = primaryHwOk;
                flags = (byte)(ext.ReplicaFlags & MsrVolumeExtent.FlagHealing);
                if (newP) flags |= MsrVolumeExtent.FlagPrimaryHwOk;
                if (ext.Replica1StorageRefId != 0L && newR1) flags |= MsrVolumeExtent.FlagReplica1HwOk;
                if (hasRep2 && rep2HwOk) flags |= MsrVolumeExtent.FlagReplica2HwOk;
                ext.ReplicaFlags = flags;
                promoted = true;
                return true;
            }

            if (hasRep2 && IsCopySlotSyncHealthy(rep2HwOk, ext.Replica2DirtyGb))
            {
                SwapPrimaryWithReplica2(ext);
                bool newP = rep2HwOk;
                bool newR2 = primaryHwOk;
                flags = (byte)(ext.ReplicaFlags & MsrVolumeExtent.FlagHealing);
                if (newP) flags |= MsrVolumeExtent.FlagPrimaryHwOk;
                if (hasRep1 && rep1HwOk) flags |= MsrVolumeExtent.FlagReplica1HwOk;
                if (ext.Replica2StorageRefId != 0L && newR2) flags |= MsrVolumeExtent.FlagReplica2HwOk;
                ext.ReplicaFlags = flags;
                promoted = true;
                return true;
            }

            return false;
        }

        public static void SwapPrimaryWithReplica1(MsrVolumeExtent ext)
        {
            long tmpRef = ext.StorageRefId;
            byte tmpMask = ext.BayMask;
            float tmpDirty = ext.PrimaryDirtyGb;

            ext.StorageRefId = ext.Replica1StorageRefId;
            ext.BayMask = ext.Replica1BayMask;
            ext.PrimaryDirtyGb = ext.Replica1DirtyGb;

            ext.Replica1StorageRefId = tmpRef;
            ext.Replica1BayMask = tmpMask;
            ext.Replica1DirtyGb = tmpDirty;

            // Cancel any in-flight primary move since primary ownership moved to the surviving peer
            ext.MovingToStorageRefId = 0L;
            ext.MovingToBayMask = 0;
            ext.MoveDoneGb = 0f;
            ext.MoveTotalGb = 0f;
            ext.LastMoveRateGBps = 0f;
            ext.IsBackgroundDrsMove = false;
        }

        public static void SwapPrimaryWithReplica2(MsrVolumeExtent ext)
        {
            long tmpRef = ext.StorageRefId;
            byte tmpMask = ext.BayMask;
            float tmpDirty = ext.PrimaryDirtyGb;

            ext.StorageRefId = ext.Replica2StorageRefId;
            ext.BayMask = ext.Replica2BayMask;
            ext.PrimaryDirtyGb = ext.Replica2DirtyGb;

            ext.Replica2StorageRefId = tmpRef;
            ext.Replica2BayMask = tmpMask;
            ext.Replica2DirtyGb = tmpDirty;

            ext.MovingToStorageRefId = 0L;
            ext.MovingToBayMask = 0;
            ext.MoveDoneGb = 0f;
            ext.MoveTotalGb = 0f;
            ext.LastMoveRateGBps = 0f;
            ext.IsBackgroundDrsMove = false;
        }

        /// <summary>
        /// Handles permanent loss (dismantle or VDEV fault) of a specific shelf/bay on an HA extent.
        /// Returns true if a surviving SyncHealthy copy kept the data alive (0.0 s downtime, 0 data lost!),
        /// or false if the LAST SyncHealthy copy was destroyed (true catastrophic data loss).
        /// </summary>
        public static bool TrySurviveCopyDestruction(
            MsrVolumeExtent ext,
            long destroyedStorageRefId,
            byte affectedBayMask,
            bool primaryHwOkAfter,
            bool rep1HwOkAfter,
            bool rep2HwOkAfter,
            bool detachDestroyedSlot,
            float fullHealGb = 1f)
        {
            if (ext == null || destroyedStorageRefId == 0L) return false;

            bool hitPrimary = ext.StorageRefId == destroyedStorageRefId &&
                              (affectedBayMask == 0xFF || (ext.BayMask & affectedBayMask) != 0);
            bool hitRep1 = ext.Replica1StorageRefId == destroyedStorageRefId &&
                           (affectedBayMask == 0xFF || (ext.Replica1BayMask & affectedBayMask) != 0);
            bool hitRep2 = ext.Replica2StorageRefId == destroyedStorageRefId &&
                           (affectedBayMask == 0xFF || (ext.Replica2BayMask & affectedBayMask) != 0);

            if (!hitPrimary && !hitRep1 && !hitRep2)
                return true;

            bool pOk = !hitPrimary && primaryHwOkAfter;
            bool r1Ok = !hitRep1 && rep1HwOkAfter;
            bool r2Ok = !hitRep2 && rep2HwOkAfter;

            bool survived = EvaluateAndPromoteSyncHealthyCopy(ext, pOk, r1Ok, r2Ok, out _);
            if (!survived)
                return false;

            float healMarkGb = Math.Max(1f, fullHealGb);

            // After promotion, the destroyed shelf is guaranteed to be in Replica1 or Replica2 (not Primary).
            if (ext.Replica1StorageRefId == destroyedStorageRefId &&
                (affectedBayMask == 0xFF || (ext.Replica1BayMask & affectedBayMask) != 0))
            {
                if (detachDestroyedSlot)
                {
                    ext.Replica1StorageRefId = 0L;
                    ext.Replica1BayMask = 0xFF;
                    ext.Replica1DirtyGb = 0f;
                    // Shift Replica2 into Replica1 slot for tidy packing
                    if (ext.Replica2StorageRefId != 0L)
                    {
                        ext.Replica1StorageRefId = ext.Replica2StorageRefId;
                        ext.Replica1BayMask = ext.Replica2BayMask;
                        ext.Replica1DirtyGb = ext.Replica2DirtyGb;
                        ext.Replica2StorageRefId = 0L;
                        ext.Replica2BayMask = 0xFF;
                        ext.Replica2DirtyGb = 0f;
                    }
                    // Skip 30 s grace so cross-peer self-healing begins immediately on next tick!
                    ext.OutageGraceSec = HaOutageGraceSec;
                }
                else
                {
                    ext.Replica1DirtyGb = Math.Max(ext.Replica1DirtyGb, healMarkGb);
                    ext.ReplicaFlags |= MsrVolumeExtent.FlagHealing;
                }
            }
            else if (ext.Replica2StorageRefId == destroyedStorageRefId &&
                     (affectedBayMask == 0xFF || (ext.Replica2BayMask & affectedBayMask) != 0))
            {
                if (detachDestroyedSlot)
                {
                    ext.Replica2StorageRefId = 0L;
                    ext.Replica2BayMask = 0xFF;
                    ext.Replica2DirtyGb = 0f;
                    ext.OutageGraceSec = HaOutageGraceSec;
                }
                else
                {
                    ext.Replica2DirtyGb = Math.Max(ext.Replica2DirtyGb, healMarkGb);
                    ext.ReplicaFlags |= MsrVolumeExtent.FlagHealing;
                }
            }

            return true;
        }

        /// <summary>
        /// Computes East-West synchronous replication LAN latency penalty (ms) when cross-rack LAN traffic
        /// exceeds 90% of <c>TotalLanFabricGbps / 8</c> (GB/s).
        /// </summary>
        public static float ComputeSyncReplicationLanDelayMs(float activeLanTrafficGBps, float totalLanFabricGbps)
        {
            if (activeLanTrafficGBps <= 0.001f) return 0f;
            float lanCapGBps = totalLanFabricGbps / 8f;
            if (lanCapGBps <= 0.001f) return HaLanLatencyMaxDelayMs;

            float util = activeLanTrafficGBps / lanCapGBps;
            if (util <= HaLanLatencyThresholdFrac) return 0f;

            float over = Math.Min(1.0f, (util - HaLanLatencyThresholdFrac) / 0.50f);
            return HaLanLatencyMaxDelayMs * (0.35f * over + 0.65f * over * over);
        }
    }
}
