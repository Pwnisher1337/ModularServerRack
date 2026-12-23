using System;
using System.Collections.Generic;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Always-on Storage DRS: hot-VDEV load spreading, balanced pool widening, stripe equalization, and standby reconsolidation.
    /// </summary>
    internal static class MsrStorageDrsEngine
    {
        private static float _drsBalanceSweepTimer;

        internal static void ResetScratchState()
        {
            _drsBalanceSweepTimer = 0f;
        }

        internal static void NudgeSweep(float minTimerSec = 2.5f)
        {
            if (_drsBalanceSweepTimer < minTimerSec)
                _drsBalanceSweepTimer = minTimerSec;
        }

        // =====================================================================
        // ALWAYS-ON STORAGE DRS (Anti-Lag Spread + Balanced Widen + Consolidated Standby)
        // =====================================================================
        public static void TickStorageDrs(
            List<MsrNetworkBucket> buckets,
            Dictionary<MsrNetworkBucket, List<MsrActiveContract>> contractsByBucket,
            float dt)
        {
            if (buckets == null || dt <= 0f || MsrHypervisorContext.WorldLoadGraceRemainingSec > 0f)
                return;

            _drsBalanceSweepTimer += dt;
            bool runPeriodicSweep = _drsBalanceSweepTimer >= 2.5f;
            if (runPeriodicSweep)
                _drsBalanceSweepTimer = 0f;

            for (int b = 0; b < buckets.Count; b++)
            {
                MsrNetworkBucket net = buckets[b];
                if (net == null || net.TotalLanFabricGbps <= 0.1f) continue;
                if (!contractsByBucket.TryGetValue(net, out var netContracts) || netContracts == null || netContracts.Count == 0)
                    continue;

                foreach (var kv in net.StorageByGroup)
                {
                    string grpName = kv.Key;
                    var slist = kv.Value;
                    if (slist == null || slist.Count < 2) continue;
                    if (MsrHypervisorContext.GetClusterRole(net.ScopeId, grpName) == MsrClusterRole.ResearchLab)
                        continue;

                    float thinRatio = MsrHypervisorContext.NormalizeSanThinRatio(
                        MsrHypervisorContext.GetGroupSanThinRatio(net.ScopeId, grpName));

                    // Collect online active non-maintenance arrays in this cluster
                    MsrStorageVolumeScheduler.CandidateArraysScratch.Clear();
                    for (int i = 0; i < slist.Count; i++)
                    {
                        if (!(slist[i] is MsrStorageServer srv) || srv.IsBeingDestroyed) continue;
                        if (MsrStorageVolumeScheduler.IsStorageFencedForMaintenance(srv.ReferenceId)) continue;
                        MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(srv.ReferenceId);
                        if (arr == null || !arr.IsOnlineThisTick || arr.Health == MsrArrayHealth.Offline || arr.Health == MsrArrayHealth.Empty || arr.UsableTb <= 0.01f)
                            continue;
                        MsrStorageVolumeScheduler.CandidateArraysScratch.Add(arr);
                    }
                    if (MsrStorageVolumeScheduler.CandidateArraysScratch.Count < 2) continue;

                    // Partition online active arrays by zpool first so DRS evaluates relative skew within each zpool
                    // (preventing endless ping-pong moves when an entire zpool is uniformly at 78%-90% physical fill!)
                    MsrStorageVolumeScheduler.DistinctPoolsScratch.Clear();
                    for (int i = 0; i < MsrStorageVolumeScheduler.CandidateArraysScratch.Count; i++)
                    {
                        MsrStorageArrayState arr = MsrStorageVolumeScheduler.CandidateArraysScratch[i];
                        if (arr.DrsCooldownSec > 0f)
                            arr.DrsCooldownSec = Math.Max(0f, arr.DrsCooldownSec - dt);

                        string pk = MsrStorageVolumeScheduler.NormalizePoolKey(arr.PoolName);
                        bool seen = false;
                        for (int j = 0; j < MsrStorageVolumeScheduler.DistinctPoolsScratch.Count; j++)
                        {
                            if (string.Equals(MsrStorageVolumeScheduler.DistinctPoolsScratch[j], pk, StringComparison.OrdinalIgnoreCase)) { seen = true; break; }
                        }
                        if (!seen) MsrStorageVolumeScheduler.DistinctPoolsScratch.Add(pk);
                    }

                    for (int pi = 0; pi < MsrStorageVolumeScheduler.DistinctPoolsScratch.Count; pi++)
                    {
                        string poolKey = MsrStorageVolumeScheduler.DistinctPoolsScratch[pi];
                        MsrStorageVolumeScheduler.PoolArraysScratch.Clear();
                        float poolUsableTb = 0f;
                        float poolLiveTb = 0f;
                        float poolEffIo = 0f;
                        float poolFgIo = 0f;
                        bool anyPoolMoveInFlight = false;

                        for (int i = 0; i < MsrStorageVolumeScheduler.CandidateArraysScratch.Count; i++)
                        {
                            MsrStorageArrayState cand = MsrStorageVolumeScheduler.CandidateArraysScratch[i];
                            if (!string.Equals(MsrStorageVolumeScheduler.NormalizePoolKey(cand.PoolName), poolKey, StringComparison.OrdinalIgnoreCase))
                                continue;
                            MsrStorageVolumeScheduler.PoolArraysScratch.Add(cand);
                            poolUsableTb += cand.UsableTb;
                            poolLiveTb += cand.LiveUsedTb;
                            poolEffIo += cand.EffectiveIoGbps;
                            float cFg = cand.LiveIoGbps > cand.MoveIoGbps ? (cand.LiveIoGbps - cand.MoveIoGbps) : 0f;
                            poolFgIo += cFg;
                            if (cand.HasMovingVolume || cand.MoveIoGbps > 0.01f)
                                anyPoolMoveInFlight = true;
                        }
                        if (MsrStorageVolumeScheduler.PoolArraysScratch.Count < 2) continue;

                        // Serialize background DRS to at most 1 active move per zpool so extents settle cleanly without overshooting
                        if (anyPoolMoveInFlight)
                        {
                            for (int i = 0; i < MsrStorageVolumeScheduler.PoolArraysScratch.Count; i++)
                            {
                                MsrStorageVolumeScheduler.PoolArraysScratch[i].DrsHotSeconds = 0f;
                                MsrStorageVolumeScheduler.PoolArraysScratch[i].DrsIdleSeconds = 0f;
                            }
                            continue;
                        }

                        if (runPeriodicSweep)
                        {
                            if (TryWidenBalancedPoolContracts(grpName, poolKey, MsrStorageVolumeScheduler.PoolArraysScratch, netContracts, thinRatio) ||
                                TryEqualizeZpoolStripeWeights(grpName, poolKey, MsrStorageVolumeScheduler.PoolArraysScratch, netContracts, thinRatio))
                            {
                                continue;
                            }
                        }

                        float poolAvgPhys = poolUsableTb > 0.01f ? (poolLiveTb / poolUsableTb) : 0f;
                        float poolAvgIo = poolEffIo > 0.01f ? (poolFgIo / poolEffIo) : 0f;

                        for (int i = 0; i < MsrStorageVolumeScheduler.PoolArraysScratch.Count; i++)
                        {
                            MsrStorageArrayState arr = MsrStorageVolumeScheduler.PoolArraysScratch[i];
                            if (arr.DrsCooldownSec > 0.01f)
                            {
                                arr.DrsHotSeconds = 0f;
                                arr.DrsIdleSeconds = 0f;
                                continue;
                            }

                            float fgIo = arr.LiveIoGbps > arr.MoveIoGbps ? (arr.LiveIoGbps - arr.MoveIoGbps) : 0f;
                            float ioUtil = arr.EffectiveIoGbps > 0.01f ? (fgIo / arr.EffectiveIoGbps) : 0f;
                            float physUtil = arr.UsableTb > 0.01f ? (arr.LiveUsedTb / arr.UsableTb) : 0f;

                            // Only trigger hot-array offload when THIS VDEV is meaningfully hotter/fuller than its own zpool average!
                            bool relHotIo = ioUtil > MsrStorageArrayMath.DrsSpreadIoTriggerFrac && ioUtil > poolAvgIo + 0.14f;
                            bool relHotPhys = physUtil > 0.84f && physUtil > poolAvgPhys + 0.08f;

                            if (relHotIo || relHotPhys)
                            {
                                arr.DrsHotSeconds += dt;
                                arr.DrsIdleSeconds = 0f;
                                if (arr.DrsHotSeconds >= 2.0f)
                                {
                                    if (TrySpreadHotArrayLoad(net, grpName, arr, MsrStorageVolumeScheduler.PoolArraysScratch, netContracts, thinRatio))
                                    {
                                        arr.DrsHotSeconds = 0f;
                                        break;
                                    }
                                    arr.DrsHotSeconds = 0f;
                                }
                            }
                            else
                            {
                                arr.DrsHotSeconds = Math.Max(0f, arr.DrsHotSeconds - dt * 1.5f);
                                if (arr.HostedVolumeCount > 0 && ioUtil <= 0.48f && physUtil <= 0.75f)
                                    arr.DrsIdleSeconds += dt;
                                else
                                    arr.DrsIdleSeconds = 0f;
                            }
                        }
                    }
                }
            }
        }

        internal static bool TrySpreadHotArrayLoad(
            MsrNetworkBucket net,
            string grpName,
            MsrStorageArrayState hotArr,
            List<MsrStorageArrayState> clusterArrays,
            List<MsrActiveContract> contracts,
            float effThin)
        {
            string hotPool = MsrStorageVolumeScheduler.NormalizePoolKey(hotArr.PoolName);
            float hotFgIo = hotArr.LiveIoGbps > hotArr.MoveIoGbps ? (hotArr.LiveIoGbps - hotArr.MoveIoGbps) : 0f;
            if (hotArr.PrevTickLiveIoGbps > hotFgIo) hotFgIo = hotArr.PrevTickLiveIoGbps;

            // Pick coolest healthy sibling strictly within the SAME SAN Pool (never cross named SAN Pool boundaries!)
            MsrStorageArrayState bestDst = null;
            float bestDstScore = float.MinValue;
            for (int i = 0; i < clusterArrays.Count; i++)
            {
                MsrStorageArrayState cand = clusterArrays[i];
                if (cand.StorageRefId == hotArr.StorageRefId || cand.HasMovingVolume || cand.MoveIoGbps > 0.01f || cand.IsSanFull)
                    continue;
                if (!string.Equals(MsrStorageVolumeScheduler.NormalizePoolKey(cand.PoolName), hotPool, StringComparison.OrdinalIgnoreCase))
                    continue;

                float candFgIo = MsrStoragePlacementMath.GetObservedArrayLiveIoGbps(cand);
                float ioUtil = cand.EffectiveIoGbps > 0.01f ? (candFgIo / cand.EffectiveIoGbps) : 1f;
                float freePhys = Math.Max(0f, cand.UsableTb * MsrStorageArrayMath.SafeConsolidatePhysFrac - cand.LiveUsedTb);
                if (ioUtil >= 0.56f || freePhys <= 0.4f) continue;

                float freeSafeIo = Math.Max(0f, cand.EffectiveIoGbps * MsrStorageArrayMath.SafeConsolidateIoFrac - candFgIo);
                float score = freeSafeIo * 10f + freePhys * 0.5f + (cand.IsNvmeStandby ? -5f : 15f); // prefer already-warm quiet peers before waking standby
                if (score > bestDstScore)
                {
                    bestDstScore = score;
                    bestDst = cand;
                }
            }
            if (bestDst == null) return false;

            // Find best stationary contract extent on hotArr that is ACTUALLY over-weighted on hotArr relative to bestDst
            // (never skew an already-balanced N-VDEV stripe, which would fight TryEqualizeZpoolStripeWeights!)
            MsrActiveContract chosenContract = null;
            int chosenExtIdx = -1;
            float chosenDstExistingWeight = 0f;
            int extentsOnHot = 0;
            float bestExtScore = -1f;
            float hotPhysFill = hotArr.UsableTb > 0.01f ? (hotArr.LiveUsedTb / hotArr.UsableTb) : 1f;
            float dstPhysFill = bestDst.UsableTb > 0.01f ? (bestDst.LiveUsedTb / bestDst.UsableTb) : 1f;

            for (int ci = 0; ci < contracts.Count; ci++)
            {
                MsrActiveContract c = contracts[ci];
                if (c == null || c.Phase != MsrContractPhase.Running)
                    continue;
                if (!string.Equals(c.GroupName, grpName, StringComparison.OrdinalIgnoreCase)) continue;

                bool hasMoving = false;
                float dstWeightForC = 0f;
                int hotIdxForC = -1;
                for (int ei = 0; ei < c.VolumeExtents.Count; ei++)
                {
                    MsrVolumeExtent eCheck = c.VolumeExtents[ei];
                    if (eCheck.IsMoving || eCheck.NeedsResync) { hasMoving = true; break; }
                    if (eCheck.StorageRefId == hotArr.StorageRefId) hotIdxForC = ei;
                    else if (eCheck.StorageRefId == bestDst.StorageRefId) dstWeightForC += eCheck.ShareWeight;
                }
                if (hasMoving || hotIdxForC < 0) continue;

                extentsOnHot++;
                MsrVolumeExtent ext = c.VolumeExtents[hotIdxForC];
                // Never move an HA extent's Primary onto its own Replica1/Replica2 shelf!
                if (ext.Replica1StorageRefId == bestDst.StorageRefId || ext.Replica2StorageRefId == bestDst.StorageRefId)
                    continue;
                float hotDensity = ext.ShareWeight / Math.Max(1f, hotArr.UsableTb);
                float dstDensity = dstWeightForC / Math.Max(1f, bestDst.UsableTb);
                if (hotDensity <= dstDensity * 1.15f)
                    continue; // Already equally or more heavily weighted on bestDst — do not unbalance!

                float excessShare = ext.ShareWeight - dstDensity * hotArr.UsableTb;
                float estIo = Math.Max(0.25f, (c.TotalLiveStorageIoGbps + c.LiveExtraStorageIoGbps + c.TotalStorageIoGbps * 0.35f) * excessShare);
                float estLiveTb = Math.Max(0.1f, c.TotalLiveStorageTb * excessShare);
                float candScore = estIo * 4f + estLiveTb;
                if (candScore > bestExtScore)
                {
                    bestExtScore = candScore;
                    chosenContract = c;
                    chosenExtIdx = hotIdxForC;
                    chosenDstExistingWeight = dstWeightForC;
                }
            }

            if (chosenContract == null || chosenExtIdx < 0) return false;

            MsrVolumeExtent targetExt = chosenContract.VolumeExtents[chosenExtIdx];
            float extAlloc = Math.Max(0.1f, chosenContract.TotalStorageTb * targetExt.ShareWeight);
            float extLive = Math.Max(0.1f, chosenContract.TotalLiveStorageTb * targetExt.ShareWeight);
            float extLiveIo = Math.Max(0.2f, (chosenContract.TotalLiveStorageIoGbps + chosenContract.LiveExtraStorageIoGbps) * targetExt.ShareWeight);

            float dstFgIo = MsrStoragePlacementMath.GetObservedArrayLiveIoGbps(bestDst);
            float dstFreeSafeIo = Math.Max(0f, bestDst.EffectiveIoGbps * 0.66f - dstFgIo);
            float dstFreePhys = Math.Max(0f, bestDst.UsableTb * MsrStorageArrayMath.SafeConsolidatePhysFrac - bestDst.LiveUsedTb);
            float dstFreeVirt = MsrStorageVolumeScheduler.GetArrayFreeVirtualTb(bestDst, effThin);

            // Only move a whole extent when bestDst does NOT already host an extent of this contract
            // (so stripe width never collapses below pool width!) and post-move bestDst stays less full than hotArr
            bool wholeKeepsFillLower = (bestDst.LiveUsedTb + extLive) / Math.Max(1f, bestDst.UsableTb) < hotPhysFill - 0.02f;
            if (extentsOnHot >= 2 &&
                chosenDstExistingWeight <= 0.0001f &&
                wholeKeepsFillLower &&
                extLiveIo <= dstFreeSafeIo + 0.05f &&
                extLive <= dstFreePhys - 0.05f &&
                extAlloc <= dstFreeVirt + 0.05f)
            {
                byte dstMask = bestDst.Mode == MsrRaidMode.Jbod
                    ? MsrStorageVolumeScheduler.SelectJbodBayMask(bestDst, Math.Max(extAlloc, extLive), effThin)
                    : (byte)0xFF;
                targetExt.MovingToStorageRefId = bestDst.StorageRefId;
                targetExt.MovingToBayMask = dstMask;
                targetExt.MoveDoneGb = 0f;
                targetExt.MoveTotalGb = MsrStorageArrayMath.ComputeMoveTotalGb(extLive);
                targetExt.IsBackgroundDrsMove = true;
                bestDst.HasMovingVolume = true;
                bestDst.DrsCooldownSec = 15.0f;
                hotArr.HasMovingVolume = true;
                hotArr.DrsCooldownSec = 15.0f;
                MsrHypervisorContext.StateRevision++;
                return true;
            }

            // Otherwise split only up to the equalizing pair weight so hotArr and bestDst converge without overshooting!
            if (chosenContract.VolumeExtents.Count < 16 && dstFreePhys > 0.25f && dstFreeSafeIo > 0.25f && dstPhysFill < hotPhysFill - 0.03f)
            {
                float pairCap = Math.Max(1f, hotArr.UsableTb + bestDst.UsableTb);
                float idealHotWeight = (targetExt.ShareWeight + chosenDstExistingWeight) * (hotArr.UsableTb / pairCap);
                float maxEqualizeFrac = Mathf.Clamp((targetExt.ShareWeight - idealHotWeight) / Math.Max(0.01f, targetExt.ShareWeight), 0f, 0.50f);
                float splitFrac = Mathf.Min(maxEqualizeFrac, Mathf.Clamp(dstFreeSafeIo / Math.Max(0.5f, hotFgIo + dstFreeSafeIo), 0.12f, 0.50f));
                if (extLive * splitFrac > dstFreePhys * 0.92f)
                    splitFrac = Mathf.Min(splitFrac, Mathf.Clamp((dstFreePhys * 0.90f) / Math.Max(0.2f, extLive), 0f, 0.50f));

                float splitLiveCheck = chosenContract.TotalLiveStorageTb * (targetExt.ShareWeight * splitFrac);
                if ((bestDst.LiveUsedTb + splitLiveCheck) / Math.Max(1f, bestDst.UsableTb) >= (hotArr.LiveUsedTb - splitLiveCheck) / Math.Max(1f, hotArr.UsableTb))
                    return false;

                if (splitFrac >= 0.12f && targetExt.ShareWeight * splitFrac >= 0.025f)
                {
                    float moveWeight = targetExt.ShareWeight * splitFrac;
                    targetExt.ShareWeight -= moveWeight;
                    float splitAlloc = Math.Max(0.1f, chosenContract.TotalStorageTb * moveWeight);
                    float splitLive = Math.Max(0.1f, chosenContract.TotalLiveStorageTb * moveWeight);
                    byte dstMask = bestDst.Mode == MsrRaidMode.Jbod
                        ? MsrStorageVolumeScheduler.SelectJbodBayMask(bestDst, Math.Max(splitAlloc, splitLive), effThin)
                        : (byte)0xFF;

                    var splitExt = new MsrVolumeExtent
                    {
                        StorageRefId = hotArr.StorageRefId,
                        BayMask = targetExt.BayMask,
                        ShareWeight = moveWeight,
                        MovingToStorageRefId = bestDst.StorageRefId,
                        MovingToBayMask = dstMask,
                        MoveDoneGb = 0f,
                        MoveTotalGb = MsrStorageArrayMath.ComputeMoveTotalGb(splitLive),
                        IsBackgroundDrsMove = true
                    };
                    MsrStorageHaHealService.CopyNonCollidingHaReplicas(targetExt, splitExt, bestDst.StorageRefId);
                    chosenContract.VolumeExtents.Add(splitExt);
                    bestDst.HasMovingVolume = true;
                    bestDst.DrsCooldownSec = 15.0f;
                    hotArr.HasMovingVolume = true;
                    hotArr.DrsCooldownSec = 15.0f;
                    MsrHypervisorContext.StateRevision++;
                    return true;
                }
            }

            return false;
        }

        internal static bool TryWidenBalancedPoolContracts(
            string grpName,
            string poolKey,
            List<MsrStorageArrayState> poolArrays,
            List<MsrActiveContract> contracts,
            float effThin)
        {
            int targetWidth = Math.Min(MsrStoragePlacementMath.MaxPoolStripeWidth, poolArrays.Count);
            if (targetWidth < 2) return false;

            float totalPoolUsableTb = 0f;
            for (int pi = 0; pi < poolArrays.Count; pi++)
                totalPoolUsableTb += Math.Max(0f, poolArrays[pi].UsableTb);

            for (int ci = 0; ci < contracts.Count; ci++)
            {
                MsrActiveContract c = contracts[ci];
                if (c == null || c.TotalStorageTb < 0.35f) continue;
                if (c.Phase != MsrContractPhase.Running) continue;
                if (!string.Equals(c.GroupName, grpName, StringComparison.OrdinalIgnoreCase)) continue;
                if (c.VolumeExtents.Count == 0 || c.VolumeExtents.Count >= targetWidth) continue;

                // Verify contract belongs to this pool and has no active move/resync; break equal-weight ties by fullest VDEV!
                bool anyMovingOrOtherPool = false;
                int widestIdx = -1;
                float widestScore = 0f;
                float widestWeight = 0f;
                for (int ei = 0; ei < c.VolumeExtents.Count; ei++)
                {
                    MsrVolumeExtent ext = c.VolumeExtents[ei];
                    if (ext.IsMoving || ext.NeedsResync) { anyMovingOrOtherPool = true; break; }
                    MsrStorageArrayState a = MsrHypervisorContext.GetStorageArrayState(ext.StorageRefId);
                    if (a == null || !MsrStorageVolumeScheduler.ContainsArrayRefId(poolArrays, ext.StorageRefId) ||
                        !string.Equals(MsrStorageVolumeScheduler.NormalizePoolKey(a.PoolName), poolKey, StringComparison.OrdinalIgnoreCase))
                    {
                        anyMovingOrOtherPool = true;
                        break;
                    }
                    float aFill = a.UsableTb > 0.01f ? (a.LiveUsedTb / a.UsableTb) : 0f;
                    float score = ext.ShareWeight * (1.0f + aFill * 0.35f);
                    if (score > widestScore)
                    {
                        widestScore = score;
                        widestWeight = ext.ShareWeight;
                        widestIdx = ei;
                    }
                }
                if (anyMovingOrOtherPool || widestIdx < 0) continue;

                // Pick least-loaded server in poolArrays not yet hosting an extent of c
                MsrStorageArrayState bestUnbound = null;
                float bestScore = float.MinValue;
                for (int i = 0; i < poolArrays.Count; i++)
                {
                    MsrStorageArrayState cand = poolArrays[i];
                    if (cand.HasMovingVolume || cand.IsSanFull) continue;
                    bool already = false;
                    for (int ei = 0; ei < c.VolumeExtents.Count; ei++)
                    {
                        MsrVolumeExtent ex = c.VolumeExtents[ei];
                        if (ex.StorageRefId == cand.StorageRefId ||
                            ex.Replica1StorageRefId == cand.StorageRefId ||
                            ex.Replica2StorageRefId == cand.StorageRefId)
                        {
                            already = true;
                            break;
                        }
                    }
                    if (already) continue;

                    float freePhys = Math.Max(0f, cand.UsableTb * 0.94f - cand.LiveUsedTb);
                    if (freePhys < 0.35f) continue;

                    float candFgIo = MsrStoragePlacementMath.GetObservedArrayLiveIoGbps(cand);
                    float ioUtil = cand.EffectiveIoGbps > 0.01f ? (candFgIo / cand.EffectiveIoGbps) : 1f;
                    float score = (1f - ioUtil) * 50f + freePhys * 0.5f;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestUnbound = cand;
                    }
                }
                if (bestUnbound == null) continue;

                int nextCount = c.VolumeExtents.Count + 1;
                float capIdealShare = totalPoolUsableTb > 0.1f ? (bestUnbound.UsableTb / totalPoolUsableTb) : (1.0f / nextCount);
                float desiredShare = Math.Max(1.0f / nextCount, capIdealShare);
                float newShare = Math.Min(widestWeight * 0.5f, desiredShare);
                if (newShare < 0.007f) continue;

                float splitAlloc = Math.Max(0.1f, c.TotalStorageTb * newShare);
                float splitLive = Math.Max(0.05f, c.TotalLiveStorageTb * newShare);
                if (splitLive > (bestUnbound.UsableTb - bestUnbound.LiveUsedTb) * 0.90f) continue;

                MsrVolumeExtent srcExt = c.VolumeExtents[widestIdx];
                MsrStorageArrayState srcArr = MsrHypervisorContext.GetStorageArrayState(srcExt.StorageRefId);
                srcExt.ShareWeight -= newShare;
                byte dstMask = bestUnbound.Mode == MsrRaidMode.Jbod
                    ? MsrStorageVolumeScheduler.SelectJbodBayMask(bestUnbound, Math.Max(splitAlloc, splitLive), effThin)
                    : (byte)0xFF;

                var widenExt = new MsrVolumeExtent
                {
                    StorageRefId = srcExt.StorageRefId,
                    BayMask = srcExt.BayMask,
                    ShareWeight = newShare,
                    MovingToStorageRefId = bestUnbound.StorageRefId,
                    MovingToBayMask = dstMask,
                    MoveDoneGb = 0f,
                    MoveTotalGb = MsrStorageArrayMath.ComputeMoveTotalGb(splitLive),
                    IsBackgroundDrsMove = true
                };
                MsrStorageHaHealService.CopyNonCollidingHaReplicas(srcExt, widenExt, bestUnbound.StorageRefId);
                c.VolumeExtents.Add(widenExt);
                bestUnbound.HasMovingVolume = true;
                if (srcArr != null) srcArr.HasMovingVolume = true;
                MsrHypervisorContext.StateRevision++;
                return true; // One smooth stripe step per sweep per pool
            }

            return false;
        }

        internal static bool TryEqualizeZpoolStripeWeights(
            string grpName,
            string poolKey,
            List<MsrStorageArrayState> poolArrays,
            List<MsrActiveContract> contracts,
            float effThin)
        {
            if (poolArrays == null || poolArrays.Count < 2) return false;

            for (int ci = 0; ci < contracts.Count; ci++)
            {
                MsrActiveContract c = contracts[ci];
                if (c == null || c.Phase != MsrContractPhase.Running || c.TotalLiveStorageTb < 0.5f) continue;
                if (!string.Equals(c.GroupName, grpName, StringComparison.OrdinalIgnoreCase)) continue;
                if (c.VolumeExtents.Count < 2) continue;

                bool invalid = false;
                int maxIdx = -1;
                int minIdx = -1;
                float maxRatio = -1f;
                float minRatio = float.MaxValue;
                float sumCap = 0f;

                for (int ei = 0; ei < c.VolumeExtents.Count; ei++)
                {
                    MsrVolumeExtent ext = c.VolumeExtents[ei];
                    if (ext.IsMoving || ext.NeedsResync) { invalid = true; break; }
                    MsrStorageArrayState a = MsrHypervisorContext.GetStorageArrayState(ext.StorageRefId);
                    if (a == null || !MsrStorageVolumeScheduler.ContainsArrayRefId(poolArrays, ext.StorageRefId) ||
                        a.HasMovingVolume || a.DrsCooldownSec > 0.01f ||
                        !string.Equals(MsrStorageVolumeScheduler.NormalizePoolKey(a.PoolName), poolKey, StringComparison.OrdinalIgnoreCase) ||
                        a.UsableTb <= 0.1f)
                    {
                        invalid = true;
                        break;
                    }
                    sumCap += a.UsableTb;
                }
                if (invalid || sumCap <= 0.1f) continue;

                for (int ei = 0; ei < c.VolumeExtents.Count; ei++)
                {
                    MsrVolumeExtent ext = c.VolumeExtents[ei];
                    MsrStorageArrayState a = MsrHypervisorContext.GetStorageArrayState(ext.StorageRefId);
                    float idealW = a.UsableTb / sumCap;
                    float ratio = idealW > 0.001f ? (ext.ShareWeight / idealW) : 1f;
                    float aFill = a.UsableTb > 0.01f ? (a.LiveUsedTb / a.UsableTb) : 0f;
                    float hiScore = ratio + aFill * 0.04f;
                    float loScore = ratio + aFill * 0.04f;
                    if (hiScore > maxRatio) { maxRatio = hiScore; maxIdx = ei; }
                    if (loScore < minRatio) { minRatio = loScore; minIdx = ei; }
                }

                if (maxIdx < 0 || minIdx < 0 || maxIdx == minIdx)
                    continue;

                MsrVolumeExtent heavyExt = c.VolumeExtents[maxIdx];
                MsrVolumeExtent lightExt = c.VolumeExtents[minIdx];
                MsrStorageArrayState heavyArr = MsrHypervisorContext.GetStorageArrayState(heavyExt.StorageRefId);
                MsrStorageArrayState lightArr = MsrHypervisorContext.GetStorageArrayState(lightExt.StorageRefId);
                if (heavyArr == null || lightArr == null || lightArr.IsSanFull) continue;
                if (heavyExt.Replica1StorageRefId == lightArr.StorageRefId || heavyExt.Replica2StorageRefId == lightArr.StorageRefId)
                    continue;

                float idealHeavyW = heavyArr.UsableTb / sumCap;
                float idealLightW = lightArr.UsableTb / sumCap;
                float rawMaxRatio = idealHeavyW > 0.001f ? (heavyExt.ShareWeight / idealHeavyW) : 1f;
                float rawMinRatio = idealLightW > 0.001f ? (lightExt.ShareWeight / idealLightW) : 1f;
                if ((rawMaxRatio - rawMinRatio) < 0.35f)
                    continue;
                float deltaW = Math.Min(heavyExt.ShareWeight - idealHeavyW, idealLightW - lightExt.ShareWeight) * 0.65f;
                float minDeltaW = Math.Min(0.03f, Math.Max(0.006f, 0.20f / c.VolumeExtents.Count));
                if (deltaW < minDeltaW) continue;

                float moveLive = Math.Max(0.05f, c.TotalLiveStorageTb * deltaW);
                float moveAlloc = Math.Max(0.05f, c.TotalStorageTb * deltaW);
                float lightFreePhys = Math.Max(0f, lightArr.UsableTb * 0.92f - lightArr.LiveUsedTb);
                if (moveLive > lightFreePhys) continue;

                // Pool-fill monotonicity guard: never move blocks INTO an already-fuller high-utilization VDEV!
                float heavyPreFill = heavyArr.UsableTb > 0.01f ? (heavyArr.LiveUsedTb / heavyArr.UsableTb) : 1f;
                float heavyPostFill = heavyArr.UsableTb > 0.01f ? Math.Max(0f, heavyArr.LiveUsedTb - moveLive) / heavyArr.UsableTb : 0f;
                float lightPostFill = lightArr.UsableTb > 0.01f ? (lightArr.LiveUsedTb + moveLive) / lightArr.UsableTb : 1f;
                if (lightPostFill > 0.76f && lightPostFill >= heavyPreFill - 0.02f && lightPostFill > heavyPostFill + 0.03f)
                    continue;

                heavyExt.ShareWeight -= deltaW;
                byte dstMask = lightArr.Mode == MsrRaidMode.Jbod
                    ? MsrStorageVolumeScheduler.SelectJbodBayMask(lightArr, Math.Max(moveAlloc, moveLive), effThin)
                    : (byte)0xFF;
                var eqExt = new MsrVolumeExtent
                {
                    StorageRefId = heavyExt.StorageRefId,
                    BayMask = heavyExt.BayMask,
                    ShareWeight = deltaW,
                    MovingToStorageRefId = lightArr.StorageRefId,
                    MovingToBayMask = dstMask,
                    MoveDoneGb = 0f,
                    MoveTotalGb = MsrStorageArrayMath.ComputeMoveTotalGb(moveLive),
                    IsBackgroundDrsMove = true
                };
                MsrStorageHaHealService.CopyNonCollidingHaReplicas(heavyExt, eqExt, lightArr.StorageRefId);
                c.VolumeExtents.Add(eqExt);
                heavyArr.HasMovingVolume = true;
                heavyArr.DrsCooldownSec = 15.0f;
                lightArr.HasMovingVolume = true;
                lightArr.DrsCooldownSec = 15.0f;
                MsrHypervisorContext.StateRevision++;
                return true;
            }
            return false;
        }

        internal static bool TryReconsolidatePoolToStandby(
            string grpName,
            List<MsrStorageArrayState> poolArrays,
            List<MsrActiveContract> contracts,
            float effThin,
            bool forceNow)
        {
            // Find lightest-loaded warm server in this Consolidated pool
            MsrStorageArrayState drainSrc = null;
            float lightestLoad = float.MaxValue;
            int warmCount = 0;

            for (int i = 0; i < poolArrays.Count; i++)
            {
                MsrStorageArrayState cand = poolArrays[i];
                if (cand.HostedVolumeCount <= 0) continue;
                warmCount++;
                if (cand.HasMovingVolume || cand.MoveIoGbps > 0.01f) continue;
                if (!forceNow && (cand.DrsIdleSeconds < 25.0f || cand.DrsCooldownSec > 0.01f)) continue;

                float candFgIo = MsrStoragePlacementMath.GetObservedArrayLiveIoGbps(cand);
                float metric = candFgIo * 4f + cand.LiveUsedTb * 0.25f + cand.HostedVolumeCount * 2f;
                if (metric < lightestLoad)
                {
                    lightestLoad = metric;
                    drainSrc = cand;
                }
            }

            if (drainSrc == null || warmCount < 2) return false;

            // Verify there is a warm sibling in the same pool that can absorb drainSrc's extents within <=58% conservative I/O and <=82% physical TB
            float needVirt = 0f;
            float needLive = 0f;
            float needIo = 0f;
            int extCount = 0;

            for (int ci = 0; ci < contracts.Count; ci++)
            {
                MsrActiveContract c = contracts[ci];
                if (c == null || c.Phase != MsrContractPhase.Running) continue;
                if (!string.Equals(c.GroupName, grpName, StringComparison.OrdinalIgnoreCase)) continue;
                for (int ei = 0; ei < c.VolumeExtents.Count; ei++)
                {
                    MsrVolumeExtent ext = c.VolumeExtents[ei];
                    if (ext.StorageRefId != drainSrc.StorageRefId) continue;
                    if (ext.IsMoving || ext.NeedsResync) return false;
                    extCount++;
                    needVirt += c.TotalStorageTb * ext.ShareWeight;
                    needLive += c.TotalLiveStorageTb * ext.ShareWeight;
                    float liveExtIo = (c.TotalLiveStorageIoGbps + c.LiveExtraStorageIoGbps) * ext.ShareWeight;
                    float nomExtIo = c.TotalStorageIoGbps * ext.ShareWeight * 0.85f;
                    needIo += Math.Max(0.15f, Math.Max(liveExtIo, nomExtIo));
                }
            }
            if (extCount == 0) return false;

            MsrStorageArrayState bestWarmPeer = null;
            float bestPeerScore = float.MinValue;
            for (int i = 0; i < poolArrays.Count; i++)
            {
                MsrStorageArrayState peer = poolArrays[i];
                if (peer.StorageRefId == drainSrc.StorageRefId || peer.HostedVolumeCount <= 0 || peer.HasMovingVolume || peer.MoveIoGbps > 0.01f || peer.IsSanFull)
                    continue;
                if (!forceNow && peer.DrsCooldownSec > 0.01f)
                    continue;

                float peerNomIo = 0f;
                bool peerIsReplicaOfDrainSrc = false;
                for (int ci = 0; ci < contracts.Count; ci++)
                {
                    MsrActiveContract c = contracts[ci];
                    if (c == null || !string.Equals(c.GroupName, grpName, StringComparison.OrdinalIgnoreCase)) continue;
                    for (int ei = 0; ei < c.VolumeExtents.Count; ei++)
                    {
                        MsrVolumeExtent ext = c.VolumeExtents[ei];
                        if (ext.StorageRefId == drainSrc.StorageRefId &&
                            (ext.Replica1StorageRefId == peer.StorageRefId || ext.Replica2StorageRefId == peer.StorageRefId))
                        {
                            peerIsReplicaOfDrainSrc = true;
                            break;
                        }
                        if (ext.StorageRefId == peer.StorageRefId && !ext.NeedsResync)
                            peerNomIo += c.TotalStorageIoGbps * ext.ShareWeight * 0.85f;
                    }
                    if (peerIsReplicaOfDrainSrc) break;
                }
                if (peerIsReplicaOfDrainSrc) continue;
                float peerConservativeIo = Math.Max(MsrStoragePlacementMath.GetObservedArrayLiveIoGbps(peer), peerNomIo);
                float freeVirt = MsrStorageVolumeScheduler.GetArrayFreeVirtualTb(peer, effThin);
                float freeSafePhys = Math.Max(0f, peer.UsableTb * 0.82f - peer.LiveUsedTb);
                float freeSafeIo = Math.Max(0f, peer.EffectiveIoGbps * 0.58f - peerConservativeIo);
                if (freeVirt < needVirt - 0.02f || freeSafePhys < needLive - 0.02f || freeSafeIo < needIo - 0.02f)
                    continue;

                float score = (peerConservativeIo + needIo) / Math.Max(0.5f, peer.EffectiveIoGbps) * 40f;
                if (score > bestPeerScore)
                {
                    bestPeerScore = score;
                    bestWarmPeer = peer;
                }
            }

            if (bestWarmPeer == null) return false;

            int moved = 0;
            for (int ci = 0; ci < contracts.Count; ci++)
            {
                MsrActiveContract c = contracts[ci];
                if (c == null || !string.Equals(c.GroupName, grpName, StringComparison.OrdinalIgnoreCase)) continue;
                for (int ei = 0; ei < c.VolumeExtents.Count; ei++)
                {
                    MsrVolumeExtent ext = c.VolumeExtents[ei];
                    if (ext.StorageRefId != drainSrc.StorageRefId || ext.IsMoving || ext.NeedsResync) continue;
                    float extAlloc = Math.Max(0.1f, c.TotalStorageTb * ext.ShareWeight);
                    float extLive = Math.Max(0.05f, c.TotalLiveStorageTb * ext.ShareWeight);
                    byte dstMask = bestWarmPeer.Mode == MsrRaidMode.Jbod
                        ? MsrStorageVolumeScheduler.SelectJbodBayMask(bestWarmPeer, Math.Max(extAlloc, extLive), effThin)
                        : (byte)0xFF;

                    ext.MovingToStorageRefId = bestWarmPeer.StorageRefId;
                    ext.MovingToBayMask = dstMask;
                    ext.MoveDoneGb = 0f;
                    ext.MoveTotalGb = MsrStorageArrayMath.ComputeMoveTotalGb(extLive);
                    ext.IsBackgroundDrsMove = true;
                    moved++;
                }
            }

            if (moved > 0)
            {
                drainSrc.DrsIdleSeconds = 0f;
                drainSrc.DrsCooldownSec = 20.0f;
                drainSrc.HasMovingVolume = true;
                bestWarmPeer.DrsCooldownSec = 20.0f;
                bestWarmPeer.HasMovingVolume = true;
                MsrHypervisorContext.StateRevision++;
                return true;
            }
            return false;
        }
    }
}
