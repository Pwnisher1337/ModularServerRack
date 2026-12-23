using System;
using System.Collections.Generic;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Live Storage vMotion, VDEV evacuation, proportional extent splitting, and per-tick streaming transfers.
    /// </summary>
    internal static class MsrStorageMigrationService
    {
        private static readonly Dictionary<long, int> _moveCountByArrayScratch = new Dictionary<long, int>(32);

        internal static void ResetScratchState()
        {
            _moveCountByArrayScratch.Clear();
        }

        public static void GetServerOutgoingMoveProgress(long srcStorageRefId, out int movingCount, out float progress01)
        {
            movingCount = 0;
            progress01 = 1f;
            if (srcStorageRefId == 0L) return;

            float sumDone = 0f;
            float sumTotal = 0f;
            for (int ci = 0; ci < MsrHypervisorContext.ActiveContracts.Count; ci++)
            {
                var exts = MsrHypervisorContext.ActiveContracts[ci].VolumeExtents;
                for (int ei = 0; ei < exts.Count; ei++)
                {
                    MsrVolumeExtent ext = exts[ei];
                    if (ext.StorageRefId == srcStorageRefId && ext.IsMoving && !ext.IsIntraServerBayMove)
                    {
                        movingCount++;
                        sumDone += Math.Max(0f, ext.MoveDoneGb);
                        sumTotal += Math.Max(0.01f, ext.MoveTotalGb);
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
                    if (ext.StorageRefId == srcStorageRefId && ext.IsMoving && !ext.IsIntraServerBayMove)
                    {
                        movingCount++;
                        sumDone += Math.Max(0f, ext.MoveDoneGb);
                        sumTotal += Math.Max(0.01f, ext.MoveTotalGb);
                    }
                }
            }

            if (movingCount > 0)
                progress01 = sumTotal > 0.01f ? Mathf.Clamp01(sumDone / sumTotal) : 0f;
        }

        public static int CancelOutgoingMovesFromServer(long srcStorageRefId)
        {
            if (srcStorageRefId == 0L) return 0;
            int cancelled = 0;
            for (int ci = 0; ci < MsrHypervisorContext.ActiveContracts.Count; ci++)
            {
                var exts = MsrHypervisorContext.ActiveContracts[ci].VolumeExtents;
                for (int ei = 0; ei < exts.Count; ei++)
                {
                    MsrVolumeExtent ext = exts[ei];
                    if (ext.StorageRefId == srcStorageRefId && ext.IsMoving && !ext.IsIntraServerBayMove)
                    {
                        ext.MovingToStorageRefId = 0L;
                        ext.MovingToBayMask = 0;
                        ext.MoveDoneGb = 0f;
                        ext.MoveTotalGb = 0f;
                        ext.LastMoveRateGBps = 0f;
                        ext.IsBackgroundDrsMove = false;
                        cancelled++;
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
                    if (ext.StorageRefId == srcStorageRefId && ext.IsMoving && !ext.IsIntraServerBayMove)
                    {
                        ext.MovingToStorageRefId = 0L;
                        ext.MovingToBayMask = 0;
                        ext.MoveDoneGb = 0f;
                        ext.MoveTotalGb = 0f;
                        ext.LastMoveRateGBps = 0f;
                        ext.IsBackgroundDrsMove = false;
                        cancelled++;
                    }
                }
            }
            return cancelled;
        }

        /// <summary>
        /// Immediately cancels any in-flight inter-server Storage vMotion / DRS / Drain moves whose destination
        /// is <paramref name="dstStorageRefId"/>, preventing in-flight transfers from landing on a server that
        /// just entered Draining or Maintenance Mode.
        /// </summary>
        public static int CancelIncomingMovesToServer(long dstStorageRefId)
        {
            if (dstStorageRefId == 0L) return 0;
            int cancelled = 0;
            for (int ci = 0; ci < MsrHypervisorContext.ActiveContracts.Count; ci++)
            {
                var exts = MsrHypervisorContext.ActiveContracts[ci].VolumeExtents;
                for (int ei = 0; ei < exts.Count; ei++)
                {
                    MsrVolumeExtent ext = exts[ei];
                    if (ext.IsMoving && !ext.IsIntraServerBayMove && ext.MovingToStorageRefId == dstStorageRefId)
                    {
                        ext.MovingToStorageRefId = 0L;
                        ext.MovingToBayMask = 0;
                        ext.MoveDoneGb = 0f;
                        ext.MoveTotalGb = 0f;
                        ext.LastMoveRateGBps = 0f;
                        ext.IsBackgroundDrsMove = false;
                        cancelled++;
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
                    if (ext.IsMoving && !ext.IsIntraServerBayMove && ext.MovingToStorageRefId == dstStorageRefId)
                    {
                        ext.MovingToStorageRefId = 0L;
                        ext.MovingToBayMask = 0;
                        ext.MoveDoneGb = 0f;
                        ext.MoveTotalGb = 0f;
                        ext.LastMoveRateGBps = 0f;
                        ext.IsBackgroundDrsMove = false;
                        cancelled++;
                    }
                }
            }
            return cancelled;
        }

        /// <summary>
        /// Returns true if <paramref name="storageRefId"/> still holds any stationary non-NeedsResync contract
        /// or R&amp;D extent that should be evacuated before completing a Maintenance Drain or Drain &amp; Move.
        /// </summary>
        internal static bool HasMovableHostedExtents(long storageRefId)
        {
            if (storageRefId == 0L) return false;
            for (int ci = 0; ci < MsrHypervisorContext.ActiveContracts.Count; ci++)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[ci];
                if (c == null || c.Phase == MsrContractPhase.Completed || c.Phase == MsrContractPhase.Failed) continue;
                var exts = c.VolumeExtents;
                for (int ei = 0; ei < exts.Count; ei++)
                {
                    MsrVolumeExtent ext = exts[ei];
                    if ((ext.StorageRefId == storageRefId || ext.Replica1StorageRefId == storageRefId || ext.Replica2StorageRefId == storageRefId) &&
                        !ext.NeedsResync && !ext.IsMoving)
                        return true;
                }
            }
            foreach (var kv in MsrHypervisorContext.RdVolumeExtentsByGroup)
            {
                var rlist = kv.Value;
                if (rlist == null) continue;
                for (int ei = 0; ei < rlist.Count; ei++)
                {
                    MsrVolumeExtent ext = rlist[ei];
                    if ((ext.StorageRefId == storageRefId || ext.Replica1StorageRefId == storageRefId || ext.Replica2StorageRefId == storageRefId) &&
                        !ext.NeedsResync && !ext.IsMoving)
                        return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Initiates Storage vMotion (single contract LUN, full Evacuate Server incl. RVOL, or intra-server JBOD bay evacuation).
        /// </summary>
        public static bool TryStartMoveVolume(
            long srcStorageRefId,
            int contractId,
            long dstStorageRefId,
            int srcBayIdx,
            out string feedback)
        {
            MsrStorageArrayState srcArr = MsrHypervisorContext.GetStorageArrayState(srcStorageRefId);
            if (srcArr == null)
            {
                feedback = "Source Storage Server array not found.";
                return false;
            }

            // Ensure current server lookup map is populated if triggered directly from UI
            if (!MsrHypervisorContext.StorageServerByRefId.TryGetValue(srcStorageRefId, out MsrStorageServer srcSrv) || srcSrv == null || srcSrv.IsBeingDestroyed)
            {
                srcSrv = MsrStorageVolumeScheduler.FindLiveStorageServer(srcStorageRefId);
                if (srcSrv == null)
                {
                    feedback = "Source Storage Server is offline or destroyed.";
                    return false;
                }
            }

            string groupName = MsrServerGroups.SanitizeGroupName(srcSrv.GroupName);
            long scopeId = 0L;
            if (srcSrv.TryGetMountedRack(out MsrRack12U srcRack) && srcRack != null)
                scopeId = MsrHypervisorContext.GetNetworkScopeId(srcRack.DataCableNetwork, srcRack);
            float thinRatio = MsrHypervisorContext.GetGroupSanThinRatio(scopeId, groupName);

            // Case B: Intra-server JBOD Bay Evacuation (dstStorageRefId == srcStorageRefId && srcBayIdx >= 0)
            if (dstStorageRefId == srcStorageRefId && srcBayIdx >= 0 && srcBayIdx < 8)
            {
                if (srcArr.Mode != MsrRaidMode.Jbod)
                {
                    feedback = "Bay Evacuation is only needed on Stripe VDEVs (RAIDZ / Mirrors protect member bays automatically).";
                    return false;
                }
                if (srcArr.BayRoles[srcBayIdx] != MsrBayRole.Data)
                {
                    feedback = $"Bay {srcBayIdx + 1} has no healthy data drive to evacuate.";
                    return false;
                }

                byte excludeBit = (byte)(1 << srcBayIdx);
                float effThin = MsrHypervisorContext.NormalizeSanThinRatio(thinRatio);
                float totalFreeOtherVirt = 0f;
                float totalFreeOtherPhys = 0f;
                for (int b = 0; b < 8; b++)
                {
                    if (b == srcBayIdx || !MsrStorageArrayMath.IsActiveMemberRole(srcArr.BayRoles[b])) continue;
                    totalFreeOtherVirt += MsrStorageVolumeScheduler.GetJbodBayFreeVirtualTb(srcArr, b, effThin);
                    totalFreeOtherPhys += Math.Max(0f, MsrStorageArrayMath.GetDriveCapacityTb(srcArr.LastBayTier[b]) - srcArr.JbodBayLiveUsedTb[b]);
                }
                if (totalFreeOtherVirt < 0.05f || totalFreeOtherPhys < 0.05f)
                {
                    feedback = $"No free physical headroom on sibling bays inside '{srcSrv.DisplayName}' to evacuate Bay {srcBayIdx + 1}.";
                    return false;
                }

                int queued = 0;
                bool blockedByPhysRoom = false;
                for (int ci = 0; ci < MsrHypervisorContext.ActiveContracts.Count; ci++)
                {
                    MsrActiveContract c = MsrHypervisorContext.ActiveContracts[ci];
                    for (int ei = 0; ei < c.VolumeExtents.Count; ei++)
                    {
                        MsrVolumeExtent ext = c.VolumeExtents[ei];
                        if (ext.StorageRefId != srcStorageRefId || ext.IsMoving || ext.NeedsResync) continue;
                        if ((ext.BayMask & excludeBit) == 0) continue;

                        float extAlloc = Math.Max(0.1f, c.TotalStorageTb * ext.ShareWeight);
                        float extLive = Math.Max(0.1f, c.TotalLiveStorageTb * ext.ShareWeight);
                        float oldMaskCap = Math.Max(0.05f, MsrStorageVolumeScheduler.GetJbodMaskCapacityTb(srcArr, ext.BayMask));
                        float srcBayCap = MsrStorageArrayMath.GetDriveCapacityTb(srcArr.LastBayTier[srcBayIdx]);
                        float displacedFrac = Mathf.Clamp01(srcBayCap / oldMaskCap);
                        float displacedAlloc = extAlloc * displacedFrac;
                        float displacedLive = extLive * displacedFrac;

                        // Keep any already-included non-evacuated bays, and add sibling bays with physical + virtual headroom for the displaced share
                        byte keepMask = (byte)(ext.BayMask & ~excludeBit);
                        byte addExclude = (byte)(excludeBit | keepMask);
                        byte addMask = MsrStoragePlacementMath.SelectJbodBayMaskPhysicalSafe(
                            srcArr, displacedAlloc, displacedLive, effThin, addExclude, out _);
                        byte newMask = (byte)(keepMask | addMask);
                        if (addMask == 0 || newMask == 0 || (newMask & excludeBit) != 0)
                        {
                            blockedByPhysRoom = true;
                            continue;
                        }

                        ext.MovingToStorageRefId = srcStorageRefId;
                        ext.MovingToBayMask = newMask;
                        ext.MoveDoneGb = 0f;
                        ext.MoveTotalGb = MsrStorageArrayMath.ComputeMoveTotalGb(displacedLive);
                        // Immediately account displaced capacity on target sibling bays so subsequent contracts don't overpack the same bay
                        float addCap = MsrStorageVolumeScheduler.GetJbodMaskCapacityTb(srcArr, addMask);
                        if (addCap > 0.001f)
                        {
                            for (int b = 0; b < 8; b++)
                            {
                                if ((addMask & (1 << b)) == 0 || !MsrStorageArrayMath.IsActiveMemberRole(srcArr.BayRoles[b])) continue;
                                float frac = MsrStorageArrayMath.GetDriveCapacityTb(srcArr.LastBayTier[b]) / addCap;
                                srcArr.JbodBayAllocatedTb[b] += displacedAlloc * frac;
                                srcArr.JbodBayLiveUsedTb[b] += displacedLive * frac;
                            }
                        }
                        queued++;
                    }
                }

                string scopedKey = MsrHypervisorContext.MakeScopedGroupKey(scopeId, groupName);
                if (!string.IsNullOrEmpty(scopedKey) && MsrHypervisorContext.RdVolumeExtentsByGroup.TryGetValue(scopedKey, out var rvolList) && rvolList != null)
                {
                    float rdTb = MsrResearchEngine.GetGroupRdStorageUsedTb(scopeId, groupName);
                    for (int ei = 0; ei < rvolList.Count; ei++)
                    {
                        MsrVolumeExtent ext = rvolList[ei];
                        if (ext.StorageRefId != srcStorageRefId || ext.IsMoving) continue;
                        if ((ext.BayMask & excludeBit) == 0) continue;

                        float extRdTb = Math.Max(0.5f, rdTb * ext.ShareWeight);
                        float oldMaskCap = Math.Max(0.05f, MsrStorageVolumeScheduler.GetJbodMaskCapacityTb(srcArr, ext.BayMask));
                        float srcBayCap = MsrStorageArrayMath.GetDriveCapacityTb(srcArr.LastBayTier[srcBayIdx]);
                        float displacedRdTb = Math.Max(0.25f, extRdTb * Mathf.Clamp01(srcBayCap / oldMaskCap));
                        byte keepMask = (byte)(ext.BayMask & ~excludeBit);
                        byte addMask = MsrStoragePlacementMath.SelectJbodBayMaskPhysicalSafe(
                            srcArr, displacedRdTb, displacedRdTb, 1.0f, (byte)(excludeBit | keepMask), out _);
                        byte newMask = (byte)(keepMask | addMask);
                        if (addMask != 0 && newMask != 0 && (newMask & excludeBit) == 0)
                        {
                            ext.MovingToStorageRefId = srcStorageRefId;
                            ext.MovingToBayMask = newMask;
                            ext.MoveDoneGb = 0f;
                            ext.MoveTotalGb = MsrStorageArrayMath.ComputeMoveTotalGb(displacedRdTb);
                            float addCap = MsrStorageVolumeScheduler.GetJbodMaskCapacityTb(srcArr, addMask);
                            if (addCap > 0.001f)
                            {
                                for (int b = 0; b < 8; b++)
                                {
                                    if ((addMask & (1 << b)) == 0 || !MsrStorageArrayMath.IsActiveMemberRole(srcArr.BayRoles[b])) continue;
                                    float frac = MsrStorageArrayMath.GetDriveCapacityTb(srcArr.LastBayTier[b]) / addCap;
                                    srcArr.JbodBayAllocatedTb[b] += displacedRdTb * frac;
                                    srcArr.JbodBayLiveUsedTb[b] += displacedRdTb * frac;
                                }
                            }
                            queued++;
                        }
                        else
                        {
                            blockedByPhysRoom = true;
                        }
                    }
                }

                if (queued == 0)
                {
                    feedback = (blockedByPhysRoom || totalFreeOtherPhys < 0.1f)
                        ? $"Sibling bays inside '{srcSrv.DisplayName}' lack physical free space to evacuate Bay {srcBayIdx + 1} (use Move... / Evacuate Server instead)."
                        : $"No live volumes currently reside on Bay {srcBayIdx + 1}.";
                    return false;
                }

                MsrHypervisorContext.StateRevision++;
                feedback = $"Evacuating {queued} volume extent(s) off Bay {srcBayIdx + 1} onto sibling bays (0 LAN draw).";
                return true;
            }

            // Collect eligible destination Storage Servers STRICTLY within the same cluster AND same ZFS Pool!
            string srcPoolKey = MsrStorageVolumeScheduler.NormalizePoolKey(srcArr.PoolName);
            string srcPoolDisp = MsrStorageArrayMath.FormatPoolDisplayName(srcPoolKey);
            MsrStorageVolumeScheduler.CandidateArraysScratch.Clear();
            if (dstStorageRefId != 0L)
            {
                MsrStorageServer dstSrv = MsrStorageVolumeScheduler.FindLiveStorageServer(dstStorageRefId);
                if (dstSrv == null || dstSrv.IsBeingDestroyed)
                {
                    feedback = "Destination Storage Server is offline.";
                    return false;
                }
                if (!string.Equals(MsrServerGroups.SanitizeGroupName(dstSrv.GroupName), groupName, StringComparison.OrdinalIgnoreCase))
                {
                    feedback = "Destination Storage Server must belong to the same Cluster.";
                    return false;
                }
                if (MsrStorageVolumeScheduler.IsStorageFencedForMaintenance(dstStorageRefId))
                {
                    feedback = $"Destination '{dstSrv.DisplayName}' is currently in Maintenance Mode.";
                    return false;
                }
                MsrStorageArrayService.EnsureArrayEvaluatedForCommand(dstSrv);
                MsrStorageArrayState dstArr = MsrHypervisorContext.GetStorageArrayState(dstStorageRefId);
                if (dstArr == null || dstArr.Health == MsrArrayHealth.Offline || dstArr.IsVdevFormatInit || dstArr.UsableTb <= 0.01f)
                {
                    feedback = dstArr != null && dstArr.IsVdevFormatInit
                        ? $"Destination '{dstSrv.DisplayName}' is currently initializing / formatting."
                        : $"Destination '{dstSrv.DisplayName}' has no healthy online usable storage.";
                    return false;
                }
                if (!string.Equals(MsrStorageVolumeScheduler.NormalizePoolKey(dstArr.PoolName), srcPoolKey, StringComparison.OrdinalIgnoreCase))
                {
                    string dstPoolDisp = MsrStorageArrayMath.FormatPoolDisplayName(dstArr.PoolName);
                    feedback = $"Destination '{dstSrv.DisplayName}' belongs to '{dstPoolDisp}' — VDEV evacuation stays within '{srcPoolDisp}'. Use 'Migrate ZVOLs...' on '{srcPoolDisp}' to send ZVOLs across pools.";
                    return false;
                }
                MsrStorageVolumeScheduler.CandidateArraysScratch.Add(dstArr);
            }
            else
            {
                // Auto-select healthy sibling VDEV Shelves strictly within the SAME ZFS Pool (never spills across zpools!)
                MsrNetworkBucket srcBucket = MsrStorageHaHealService.FindBucketByScopeId(scopeId);
                if (srcBucket != null && srcBucket.StorageByGroup.TryGetValue(groupName, out var grpStorage) && grpStorage != null)
                {
                    for (int i = 0; i < grpStorage.Count; i++)
                    {
                        if (!(grpStorage[i] is MsrStorageServer candSrv) || candSrv.IsBeingDestroyed || candSrv.ReferenceId == srcStorageRefId) continue;
                        if (MsrStorageVolumeScheduler.IsStorageFencedForMaintenance(candSrv.ReferenceId)) continue;
                        MsrStorageArrayService.EnsureArrayEvaluatedForCommand(candSrv);
                        MsrStorageArrayState candArr = MsrHypervisorContext.GetStorageArrayState(candSrv.ReferenceId);
                        if (candArr != null &&
                            candArr.Health != MsrArrayHealth.Offline &&
                            !candArr.IsVdevFormatInit &&
                            candArr.UsableTb > 0.01f &&
                            string.Equals(MsrStorageVolumeScheduler.NormalizePoolKey(candArr.PoolName), srcPoolKey, StringComparison.OrdinalIgnoreCase))
                        {
                            MsrStorageVolumeScheduler.CandidateArraysScratch.Add(candArr);
                        }
                    }
                }
                else
                {
                    foreach (MsrRack12U rack in MsrRack12U.ActiveRacks)
                    {
                        if (rack == null || rack.IsBeingDestroyed || rack.IsCursor || !rack.IsEffectivelyOnline) continue;
                        long rScope = MsrHypervisorContext.GetNetworkScopeId(rack.DataCableNetwork, rack);
                        if (scopeId > 0L && rScope != scopeId) continue;
                        var structs = rack.RailBoard?.Structures;
                        if (structs == null) continue;
                        for (int i = 0; i < structs.Count; i++)
                        {
                            if (!(structs[i] is MsrStorageServer candSrv) || candSrv.IsBeingDestroyed || candSrv.ReferenceId == srcStorageRefId) continue;
                            if (MsrStorageVolumeScheduler.IsStorageFencedForMaintenance(candSrv.ReferenceId)) continue;
                            if (!string.Equals(MsrServerGroups.SanitizeGroupName(candSrv.GroupName), groupName, StringComparison.OrdinalIgnoreCase)) continue;
                            MsrStorageArrayService.EnsureArrayEvaluatedForCommand(candSrv);
                            MsrStorageArrayState candArr = MsrHypervisorContext.GetStorageArrayState(candSrv.ReferenceId);
                            if (candArr != null &&
                                candArr.Health != MsrArrayHealth.Offline &&
                                !candArr.IsVdevFormatInit &&
                                candArr.UsableTb > 0.01f &&
                                string.Equals(MsrStorageVolumeScheduler.NormalizePoolKey(candArr.PoolName), srcPoolKey, StringComparison.OrdinalIgnoreCase))
                            {
                                MsrStorageVolumeScheduler.CandidateArraysScratch.Add(candArr);
                            }
                        }
                    }
                }
            }

            if (MsrStorageVolumeScheduler.CandidateArraysScratch.Count == 0)
            {
                feedback = $"No healthy sibling VDEV in '{srcPoolDisp}' to receive evacuated extents (use 'Migrate ZVOLs...' on '{srcPoolDisp}' to send ZVOLs to another zpool).";
                return false;
            }

            int movedCount = 0;
            bool evacuateAll = contractId == -1;
            bool preferWidePoolStripe = dstStorageRefId == 0L && MsrStorageVolumeScheduler.CandidateArraysScratch.Count > 1;

            // Queue matching contract extents strictly onto sibling VDEVs in the owning zpool (supports proportional splitting!)
            for (int ci = 0; ci < MsrHypervisorContext.ActiveContracts.Count; ci++)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[ci];
                if (!evacuateAll && c.ContractId != contractId) continue;

                int origExtCount = c.VolumeExtents.Count;
                for (int ei = 0; ei < origExtCount; ei++)
                {
                    MsrVolumeExtent ext = c.VolumeExtents[ei];
                    if (ext.StorageRefId != srcStorageRefId || ext.NeedsResync) continue;
                    if (ext.IsMoving)
                    {
                        // If evacuating the whole server and this extent is aimed at a fenced/offline/intra-server target, abort & re-route it cleanly
                        if (evacuateAll && (ext.IsIntraServerBayMove || MsrStorageVolumeScheduler.IsStorageFencedForMaintenance(ext.MovingToStorageRefId)))
                        {
                            ext.MovingToStorageRefId = 0L;
                            ext.MovingToBayMask = 0;
                            ext.MoveDoneGb = 0f;
                            ext.MoveTotalGb = 0f;
                            ext.LastMoveRateGBps = 0f;
                            ext.IsBackgroundDrsMove = false;
                        }
                        else
                        {
                            continue;
                        }
                    }

                    movedCount += TryQueueContractExtentMoveOrSplit(c, ext, MsrStorageVolumeScheduler.CandidateArraysScratch, thinRatio, preferWidePoolStripe);
                }
            }

            // Include R&D Lab volumes (RVOL) on full server evacuation (-1) or explicit RVOL move (0 or -2)
            if (evacuateAll || contractId == -2 || contractId == 0)
            {
                string scopedKey = MsrHypervisorContext.MakeScopedGroupKey(scopeId, groupName);
                if (!string.IsNullOrEmpty(scopedKey) && MsrHypervisorContext.RdVolumeExtentsByGroup.TryGetValue(scopedKey, out var rvolList) && rvolList != null)
                {
                    float rdTb = MsrResearchEngine.GetGroupRdStorageUsedTb(scopeId, groupName);
                    int origCount = rvolList.Count;
                    for (int ei = 0; ei < origCount; ei++)
                    {
                        MsrVolumeExtent ext = rvolList[ei];
                        if (ext.StorageRefId != srcStorageRefId) continue;
                        if (ext.IsMoving)
                        {
                            if (evacuateAll && (ext.IsIntraServerBayMove || MsrStorageVolumeScheduler.IsStorageFencedForMaintenance(ext.MovingToStorageRefId)))
                            {
                                ext.MovingToStorageRefId = 0L;
                                ext.MovingToBayMask = 0;
                                ext.MoveDoneGb = 0f;
                                ext.MoveTotalGb = 0f;
                                ext.LastMoveRateGBps = 0f;
                                ext.IsBackgroundDrsMove = false;
                            }
                            else
                            {
                                continue;
                            }
                        }
                        float extTb = Math.Max(0.5f, rdTb * ext.ShareWeight);
                        // Exclude shelves already holding this RVOL's HA Replica1/Replica2 so Primary never collides with its own replica
                        List<MsrStorageArrayState> rdTargets = MsrStorageVolumeScheduler.CandidateArraysScratch;
                        if (ext.HasAnyReplica)
                        {
                            _nonReplicaDstScratch.Clear();
                            for (int ci = 0; ci < rdTargets.Count; ci++)
                            {
                                MsrStorageArrayState cand = rdTargets[ci];
                                if (cand != null && cand.StorageRefId != ext.Replica1StorageRefId && cand.StorageRefId != ext.Replica2StorageRefId)
                                    _nonReplicaDstScratch.Add(cand);
                            }
                            rdTargets = _nonReplicaDstScratch;
                        }
                        if (rdTargets.Count == 0) continue;

                        // RVOL is 100% live physical scratch data: always validate 1:1 physical headroom on target(s)
                        MsrStorageArrayState bestDst = PickBestPhysicalMoveTarget(rdTargets, extTb);
                        if (bestDst != null)
                        {
                            byte dstMask = bestDst.Mode == MsrRaidMode.Jbod
                                ? MsrStorageTopologyMath.WidenJbodBayMaskForRd(bestDst, 0, extTb, 0f)
                                : (byte)0xFF;
                            ext.MovingToStorageRefId = bestDst.StorageRefId;
                            ext.MovingToBayMask = dstMask;
                            ext.MoveDoneGb = 0f;
                            ext.MoveTotalGb = MsrStorageArrayMath.ComputeMoveTotalGb(extTb);
                            MsrStorageVolumeScheduler.ReserveExtentCapacity(bestDst, dstMask, extTb, extTb, isMoving: true);
                            MsrHypervisorContext.RdEvacuatedStorageRefIds.Add(srcStorageRefId);
                            MsrHypervisorContext.RdEvacuatedStorageRefIds.Remove(bestDst.StorageRefId);
                            movedCount++;
                        }
                        else if (rdTargets.Count > 1)
                        {
                            // Split large RVOL extent proportionally across multiple healthy sibling servers during Evacuate Server
                            float totalFreePhys = 0f;
                            for (int ci = 0; ci < rdTargets.Count; ci++)
                            {
                                MsrStorageArrayState c = rdTargets[ci];
                                if (c != null && !c.IsSanFull && c.Health != MsrArrayHealth.Offline)
                                    totalFreePhys += Math.Max(0f, c.UsableTb - (c.LiveUsedTb + c.PendingIncomingLiveTb));
                            }
                            if (totalFreePhys >= extTb - 0.05f && totalFreePhys > 0.1f)
                            {
                                float origWeight = ext.ShareWeight;
                                float origSrcMask = ext.BayMask;
                                bool usedOrigSlot = false;
                                for (int ci = 0; ci < rdTargets.Count; ci++)
                                {
                                    MsrStorageArrayState c = rdTargets[ci];
                                    if (c == null || c.IsSanFull || c.Health == MsrArrayHealth.Offline) continue;
                                    float freePhys = Math.Max(0f, c.UsableTb - (c.LiveUsedTb + c.PendingIncomingLiveTb));
                                    if (freePhys <= 0.05f) continue;

                                    float frac = freePhys / totalFreePhys;
                                    float subWeight = origWeight * frac;
                                    float subTb = Math.Max(0.25f, rdTb * subWeight);
                                    byte dstMask = c.Mode == MsrRaidMode.Jbod
                                        ? MsrStorageTopologyMath.WidenJbodBayMaskForRd(c, 0, subTb, 0f)
                                        : (byte)0xFF;

                                    MsrVolumeExtent targetExt;
                                    if (!usedOrigSlot)
                                    {
                                        targetExt = ext;
                                        targetExt.ShareWeight = subWeight;
                                        usedOrigSlot = true;
                                    }
                                    else
                                    {
                                        targetExt = new MsrVolumeExtent
                                        {
                                            StorageRefId = srcStorageRefId,
                                            BayMask = (byte)origSrcMask,
                                            ShareWeight = subWeight
                                        };
                                        MsrStorageHaHealService.CopyNonCollidingHaReplicas(ext, targetExt, c.StorageRefId);
                                        rvolList.Add(targetExt);
                                    }

                                    targetExt.MovingToStorageRefId = c.StorageRefId;
                                    targetExt.MovingToBayMask = dstMask;
                                    targetExt.MoveDoneGb = 0f;
                                    targetExt.MoveTotalGb = MsrStorageArrayMath.ComputeMoveTotalGb(subTb);
                                    MsrStorageVolumeScheduler.ReserveExtentCapacity(c, dstMask, subTb, subTb, isMoving: true);
                                    MsrHypervisorContext.RdEvacuatedStorageRefIds.Remove(c.StorageRefId);
                                    movedCount++;
                                }
                                if (usedOrigSlot)
                                    MsrHypervisorContext.RdEvacuatedStorageRefIds.Add(srcStorageRefId);
                            }
                        }
                    }
                }
            }

            if (movedCount == 0)
            {
                feedback = evacuateAll
                    ? $"No movable volumes left on '{srcSrv.DisplayName}' (or destination lacks free capacity)."
                    : "Volume could not be moved (already moving, needs resync, or destination full).";
                return false;
            }

            MsrHypervisorContext.StateRevision++;
            feedback = evacuateAll
                ? $"Evacuating {movedCount} volume extent(s) off '{srcSrv.DisplayName}' via Storage vMotion."
                : $"Storage vMotion started for {movedCount} volume extent(s).";
            return true;
        }

        private static readonly List<MsrStorageArrayState> _nonReplicaDstScratch = new List<MsrStorageArrayState>(16);

        internal static int TryQueueContractExtentMoveOrSplit(
            MsrActiveContract c,
            MsrVolumeExtent ext,
            List<MsrStorageArrayState> candidates,
            float thinRatio,
            bool preferWidePoolStripe)
        {
            if (c == null || ext == null || candidates == null || candidates.Count == 0)
                return 0;

            // Never move an HA extent's Primary onto its own Replica1/Replica2 shelf (would collapse RF=2/3 onto 1 shelf!)
            List<MsrStorageArrayState> effectiveCands = candidates;
            if (ext.HasAnyReplica)
            {
                _nonReplicaDstScratch.Clear();
                for (int i = 0; i < candidates.Count; i++)
                {
                    MsrStorageArrayState cand = candidates[i];
                    if (cand != null &&
                        cand.StorageRefId != ext.Replica1StorageRefId &&
                        cand.StorageRefId != ext.Replica2StorageRefId)
                    {
                        _nonReplicaDstScratch.Add(cand);
                    }
                }
                if (_nonReplicaDstScratch.Count == 0)
                    return 0;
                effectiveCands = _nonReplicaDstScratch;
            }

            float effThin = MsrHypervisorContext.NormalizeSanThinRatio(thinRatio);
            float extAlloc = Math.Max(0.1f, c.TotalStorageTb * ext.ShareWeight);
            float extLive = Math.Max(0.1f, c.TotalLiveStorageTb * ext.ShareWeight);

            // 1. Route single-destination directly when not wide-striping, OR when the extent is too small to shatter across many siblings!
            bool tooSmallToSplit = effectiveCands.Count <= 1 ||
                                   extLive < 1.5f ||
                                   ext.ShareWeight < 0.08f ||
                                   (ext.ShareWeight / effectiveCands.Count) < 0.005f;
            if (!preferWidePoolStripe || tooSmallToSplit)
            {
                MsrStorageArrayState bestDst = PickBestMoveTarget(effectiveCands, extAlloc, extLive, effThin);
                if (bestDst != null)
                {
                    byte dstMask = bestDst.Mode == MsrRaidMode.Jbod
                        ? MsrStorageVolumeScheduler.SelectJbodBayMask(bestDst, Math.Max(extAlloc, extLive), effThin)
                        : (byte)0xFF;
                    ext.MovingToStorageRefId = bestDst.StorageRefId;
                    ext.MovingToBayMask = dstMask;
                    ext.MoveDoneGb = 0f;
                    ext.MoveTotalGb = MsrStorageArrayMath.ComputeMoveTotalGb(extLive);
                    ext.IsBackgroundDrsMove = effectiveCands.Count > 1;
                    MsrStorageVolumeScheduler.ReserveExtentCapacity(bestDst, dstMask, extAlloc, extLive, isMoving: true);
                    return 1;
                }
            }

            if (effectiveCands.Count < 2)
                return 0;

            candidates = effectiveCands;

            // 2. Multi-server proportional splitting across active sibling servers (accounting for PendingIncomingLiveTb!)
            // Pass A: weight by virtual + physical headroom; Pass B (Elastic Maint Fallback): weight by physical headroom (<=95% UsableTb)
            float allocPerLive = extLive > 0.05f ? (extAlloc / extLive) : effThin;
            bool useElasticPhysicalOnly = false;
            float totalWeightCap = 0f;

            for (int i = 0; i < candidates.Count; i++)
            {
                MsrStorageArrayState cand = candidates[i];
                if (cand == null || cand.IsSanFull || cand.Health == MsrArrayHealth.Offline || cand.UsableTb <= 0.05f) continue;
                float freeVirt = MsrStorageVolumeScheduler.GetArrayFreeVirtualTb(cand, effThin);
                float freeSafePhys = Math.Max(0f, cand.UsableTb * 0.95f - (cand.LiveUsedTb + cand.PendingIncomingLiveTb));
                if (freeVirt > 0.1f && freeSafePhys > 0.1f)
                    totalWeightCap += Math.Min(freeVirt, freeSafePhys * allocPerLive);
            }

            if (totalWeightCap < extAlloc - 0.10f)
            {
                // Elastic Physical-Safe Maintenance Fallback: never deadlock volume evacuation when real physical SSD space fits!
                useElasticPhysicalOnly = true;
                totalWeightCap = 0f;
                for (int i = 0; i < candidates.Count; i++)
                {
                    MsrStorageArrayState cand = candidates[i];
                    if (cand == null || cand.IsSanFull || cand.Health == MsrArrayHealth.Offline || cand.UsableTb <= 0.05f) continue;
                    float freeSafePhys = Math.Max(0f, cand.UsableTb * 0.95f - (cand.LiveUsedTb + cand.PendingIncomingLiveTb));
                    if (freeSafePhys > 0.1f)
                        totalWeightCap += freeSafePhys;
                }
                if (totalWeightCap < extLive - 0.05f || totalWeightCap <= 0.1f)
                    return 0;
            }

            long origSrcRefId = ext.StorageRefId;
            byte origSrcMask = ext.BayMask;
            float origWeight = ext.ShareWeight;
            bool usedOrigSlot = false;
            int movedSlices = 0;

            for (int i = 0; i < candidates.Count; i++)
            {
                MsrStorageArrayState cand = candidates[i];
                if (cand == null || cand.IsSanFull || cand.Health == MsrArrayHealth.Offline || cand.UsableTb <= 0.05f) continue;

                float freeSafePhys = Math.Max(0f, cand.UsableTb * 0.95f - (cand.LiveUsedTb + cand.PendingIncomingLiveTb));
                float capScore = useElasticPhysicalOnly
                    ? freeSafePhys
                    : Math.Min(MsrStorageVolumeScheduler.GetArrayFreeVirtualTb(cand, effThin), freeSafePhys * allocPerLive);
                if (capScore <= 0.1f) continue;

                float frac = capScore / totalWeightCap;
                float subWeight = origWeight * frac;
                if (subWeight <= 0.0005f) continue;

                float subAlloc = Math.Max(0.05f, c.TotalStorageTb * subWeight);
                float subLive = Math.Max(0.05f, c.TotalLiveStorageTb * subWeight);
                byte dstMask = cand.Mode == MsrRaidMode.Jbod
                    ? MsrStorageVolumeScheduler.SelectJbodBayMask(cand, Math.Max(subAlloc, subLive), effThin)
                    : (byte)0xFF;

                MsrVolumeExtent targetSlice;
                if (!usedOrigSlot)
                {
                    targetSlice = ext;
                    targetSlice.ShareWeight = subWeight;
                    usedOrigSlot = true;
                }
                else
                {
                    targetSlice = new MsrVolumeExtent
                    {
                        StorageRefId = origSrcRefId,
                        BayMask = origSrcMask,
                        ShareWeight = subWeight
                    };
                    MsrStorageHaHealService.CopyNonCollidingHaReplicas(ext, targetSlice, cand.StorageRefId);
                    c.VolumeExtents.Add(targetSlice);
                }

                targetSlice.MovingToStorageRefId = cand.StorageRefId;
                targetSlice.MovingToBayMask = dstMask;
                targetSlice.MoveDoneGb = 0f;
                targetSlice.MoveTotalGb = MsrStorageArrayMath.ComputeMoveTotalGb(subLive);
                targetSlice.IsBackgroundDrsMove = true;
                MsrStorageVolumeScheduler.ReserveExtentCapacity(cand, dstMask, subAlloc, subLive, isMoving: true);
                movedSlices++;
            }

            if (movedSlices > 0)
            {
                MsrStorageVolumeScheduler.NormalizeShareWeights(c.VolumeExtents);
                return movedSlices;
            }

            // Fallback: if splitting skipped all micro-slices, place the whole extent on the best single sibling!
            MsrStorageArrayState fallbackDst = PickBestMoveTarget(candidates, extAlloc, extLive, effThin);
            if (fallbackDst != null)
            {
                byte dstMask = fallbackDst.Mode == MsrRaidMode.Jbod
                    ? MsrStorageVolumeScheduler.SelectJbodBayMask(fallbackDst, Math.Max(extAlloc, extLive), effThin)
                    : (byte)0xFF;
                ext.MovingToStorageRefId = fallbackDst.StorageRefId;
                ext.MovingToBayMask = dstMask;
                ext.MoveDoneGb = 0f;
                ext.MoveTotalGb = MsrStorageArrayMath.ComputeMoveTotalGb(extLive);
                ext.IsBackgroundDrsMove = true;
                MsrStorageVolumeScheduler.ReserveExtentCapacity(fallbackDst, dstMask, extAlloc, extLive, isMoving: true);
                return 1;
            }
            return 0;
        }

        private static MsrStorageArrayState PickBestMoveTarget(List<MsrStorageArrayState> candidates, float needAllocTb, float needLiveTb, float thinRatio)
        {
            MsrStorageArrayState best = null;
            float bestFree = -1f;
            MsrStorageArrayState bestPhysFallback = null;
            float bestPhysFree = -1f;
            for (int i = 0; i < candidates.Count; i++)
            {
                MsrStorageArrayState c = candidates[i];
                if (c == null || c.IsSanFull || c.Health == MsrArrayHealth.Offline || c.UsableTb <= 0.01f) continue;
                float freePhys = Math.Max(0f, c.UsableTb * 0.96f - (c.LiveUsedTb + c.PendingIncomingLiveTb));
                if (freePhys < needLiveTb - 0.02f) continue;
                if (freePhys > bestPhysFree)
                {
                    bestPhysFree = freePhys;
                    bestPhysFallback = c;
                }
                float freeVirt = MsrStorageVolumeScheduler.GetArrayFreeVirtualTb(c, thinRatio);
                if (freeVirt >= needAllocTb - 0.05f && freeVirt > bestFree)
                {
                    bestFree = freeVirt;
                    best = c;
                }
            }
            // Elastic physical-safe fallback: never leave a draining/evacuating extent stranded when real physical SSD headroom fits!
            return best ?? bestPhysFallback;
        }

        private static MsrStorageArrayState PickBestPhysicalMoveTarget(List<MsrStorageArrayState> candidates, float needLiveTb)
        {
            MsrStorageArrayState best = null;
            float bestFreePhys = -1f;
            for (int i = 0; i < candidates.Count; i++)
            {
                MsrStorageArrayState c = candidates[i];
                if (c == null || c.Health == MsrArrayHealth.Offline || c.IsSanFull) continue;
                float freePhys = Math.Max(0f, c.UsableTb - (c.LiveUsedTb + c.PendingIncomingLiveTb));
                if (freePhys >= needLiveTb - 0.05f && freePhys > bestFreePhys)
                {
                    bestFreePhys = freePhys;
                    best = c;
                }
            }
            return best;
        }

        private static void CountExtentListActiveMoves(
            List<MsrVolumeExtent> extents,
            MsrNetworkBucket net,
            string groupName,
            ref int interServerMoveCount)
        {
            if (extents == null) return;
            for (int i = 0; i < extents.Count; i++)
            {
                MsrVolumeExtent ext = extents[i];
                if (!ext.IsMoving) continue;
                if (!MsrStorageVolumeScheduler.IsStorageReachableInGroup(net, groupName, ext.StorageRefId, out _))
                    continue;
                if (ext.IsIntraServerBayMove)
                {
                    _moveCountByArrayScratch[ext.StorageRefId] =
                        (_moveCountByArrayScratch.TryGetValue(ext.StorageRefId, out int curIntra) ? curIntra : 0) + 1;
                }
                else if (MsrStorageVolumeScheduler.IsStorageReachableInGroup(net, groupName, ext.MovingToStorageRefId, out MsrStorageArrayState dstArr) &&
                         dstArr.Health != MsrArrayHealth.Offline &&
                         !MsrStorageVolumeScheduler.IsStorageFencedForMaintenance(ext.MovingToStorageRefId) &&
                         !dstArr.IsVdevFormatInit)
                {
                    _moveCountByArrayScratch[ext.StorageRefId] =
                        (_moveCountByArrayScratch.TryGetValue(ext.StorageRefId, out int curSrc) ? curSrc : 0) + 1;
                    _moveCountByArrayScratch[ext.MovingToStorageRefId] =
                        (_moveCountByArrayScratch.TryGetValue(ext.MovingToStorageRefId, out int curDst) ? curDst : 0) + 1;
                    interServerMoveCount++;
                }
            }
        }

        /// <summary>
        /// Advances all active Storage vMotion transfers and intra-server JBOD bay evacuations every 0.5 s tick (zero-GC).
        /// Runs strictly AFTER foreground VM/WAN/R&amp;D LiveIoGbps has been accumulated so scavenger DRS moves use true
        /// spare zero-lag headroom without any period-2 feedback oscillation.
        /// </summary>
        public static void TickStorageVolumeMoves(
            List<MsrNetworkBucket> buckets,
            Dictionary<MsrNetworkBucket, List<MsrActiveContract>> contractsByBucket,
            float dt)
        {
            if (buckets == null || dt <= 0f) return;

            for (int b = 0; b < buckets.Count; b++)
            {
                MsrNetworkBucket net = buckets[b];
                if (net == null) continue;
                float lanFabricGBps = net.TotalLanFabricGbps / 8f;

                _moveCountByArrayScratch.Clear();
                int interServerMoves = 0;

                if (contractsByBucket.TryGetValue(net, out var netContracts) && netContracts != null)
                {
                    for (int ci = 0; ci < netContracts.Count; ci++)
                    {
                        MsrActiveContract c = netContracts[ci];
                        if (c == null || c.VolumeExtents.Count == 0) continue;
                        CountExtentListActiveMoves(c.VolumeExtents, net, c.GroupName, ref interServerMoves);
                    }
                }

                foreach (string grp in net.AllGroupNames)
                {
                    string scopedKey = MsrHypervisorContext.MakeScopedGroupKey(net.ScopeId, grp);
                    if (!string.IsNullOrEmpty(scopedKey) &&
                        MsrHypervisorContext.RdVolumeExtentsByGroup.TryGetValue(scopedKey, out var rlist) &&
                        rlist != null && rlist.Count > 0)
                    {
                        CountExtentListActiveMoves(rlist, net, grp, ref interServerMoves);
                    }
                }

                if (_moveCountByArrayScratch.Count == 0)
                    continue;

                float freeLanGBps = lanFabricGBps > 0.001f
                    ? Math.Max(lanFabricGBps * 0.25f, lanFabricGBps - net.ActiveLanTrafficGBps)
                    : 0f;
                float perMoveLanGBps = interServerMoves > 0 ? (freeLanGBps / interServerMoves) : freeLanGBps;

                if (netContracts != null)
                {
                    for (int ci = 0; ci < netContracts.Count; ci++)
                    {
                        MsrActiveContract c = netContracts[ci];
                        if (c == null || c.VolumeExtents.Count == 0) continue;
                        TickExtentListMoves(c.VolumeExtents, net, c.GroupName, perMoveLanGBps, dt, c.TotalLiveStorageTb);
                    }
                }

                foreach (string grp in net.AllGroupNames)
                {
                    string scopedKey = MsrHypervisorContext.MakeScopedGroupKey(net.ScopeId, grp);
                    if (!string.IsNullOrEmpty(scopedKey) &&
                        MsrHypervisorContext.RdVolumeExtentsByGroup.TryGetValue(scopedKey, out var rlist) &&
                        rlist != null && rlist.Count > 0)
                    {
                        float rdTb = MsrResearchEngine.GetGroupRdStorageUsedTb(net.ScopeId, grp);
                        TickExtentListMoves(rlist, net, grp, perMoveLanGBps, dt, rdTb);
                    }
                }
            }
        }

        private static void TickExtentListMoves(
            List<MsrVolumeExtent> extents,
            MsrNetworkBucket net,
            string groupName,
            float perMoveLanGBps,
            float dt,
            float totalOwnerLiveTb = 0f)
        {
            bool anyCompleted = false;
            for (int i = 0; i < extents.Count; i++)
            {
                MsrVolumeExtent ext = extents[i];
                if (!ext.IsMoving) continue;

                if (!MsrStorageVolumeScheduler.IsStorageReachableInGroup(net, groupName, ext.StorageRefId, out MsrStorageArrayState srcArr))
                    continue; // pause on transient source offline

                MsrStorageArrayState completedDstArr = null;
                int srcShares = _moveCountByArrayScratch.TryGetValue(srcArr.StorageRefId, out int sc) && sc > 1 ? sc : 1;

                if (ext.IsIntraServerBayMove)
                {
                    // Intra-server JBOD bay evacuation: 0 LAN draw, write wear ONLY onto target bays!
                    float srcIo = 0f;
                    float dstIo = 0f;
                    for (int bay = 0; bay < 8; bay++)
                    {
                        if (!MsrStorageArrayMath.IsActiveMemberRole(srcArr.BayRoles[bay])) continue;
                        float bio = MsrStorageArrayMath.GetDriveThroughputGbps(srcArr.LastBayTier[bay]);
                        if ((ext.BayMask & (1 << bay)) != 0 && (ext.MovingToBayMask & (1 << bay)) == 0)
                            srcIo += bio;
                        if ((ext.MovingToBayMask & (1 << bay)) != 0)
                            dstIo += bio;
                    }
                    if (srcIo <= 0.001f || dstIo <= 0.001f) continue;
                    float rate = Math.Max(0.20f, Math.Min(srcIo, dstIo) * 0.65f) / srcShares;
                    float deltaGb = rate * dt;
                    ext.LastMoveRateGBps = rate;
                    ext.MoveDoneGb = Math.Min(ext.MoveTotalGb, ext.MoveDoneGb + deltaGb);
                    srcArr.MoveIoGbps += rate;
                    srcArr.LiveReadIoGbps += rate * 0.5f;
                    srcArr.LiveWriteIoGbps += rate * 0.5f;
                    srcArr.LiveIoGbps += rate;
                    byte writeOnlyMask = (byte)(ext.MovingToBayMask & ~ext.BayMask);
                    if (writeOnlyMask == 0) writeOnlyMask = ext.MovingToBayMask;
                    MsrStorageTopologyMath.AccumulateWriteGb(srcArr, writeOnlyMask, deltaGb, allowWriteAmp: false);
                }
                else
                {
                    // Inter-server Storage vMotion over cluster LAN fabric
                    if (!MsrStorageVolumeScheduler.IsStorageReachableInGroup(net, groupName, ext.MovingToStorageRefId, out MsrStorageArrayState dstArr))
                        continue; // pause cleanly on transient destination offline
                    if (dstArr.Health == MsrArrayHealth.Offline ||
                        MsrStorageVolumeScheduler.IsStorageFencedForMaintenance(ext.MovingToStorageRefId) ||
                        dstArr.IsVdevFormatInit)
                    {
                        // Destination failed fatally or entered Maintenance/Draining/Init: abort incoming move so data never lands on a fenced VDEV!
                        ext.MovingToStorageRefId = 0L;
                        ext.MovingToBayMask = 0;
                        ext.MoveDoneGb = 0f;
                        ext.MoveTotalGb = 0f;
                        ext.LastMoveRateGBps = 0f;
                        ext.IsBackgroundDrsMove = false;
                        continue;
                    }
                    if (perMoveLanGBps <= 0.001f) continue;

                    completedDstArr = dstArr;
                    int dstShares = _moveCountByArrayScratch.TryGetValue(dstArr.StorageRefId, out int dc) && dc > 1 ? dc : 1;

                    float rate;
                    if (ext.IsBackgroundDrsMove)
                    {
                        // Scavenger-priority Storage DRS QoS: measures PURE foreground workload I/O (never previous
                        // tick's MoveIoGbps!) so background pool moves/rebalances stream at a rock-steady rate
                        // with zero flapping and zero queue lag on running VMs.
                        float srcFgNow = srcArr.LiveIoGbps > srcArr.MoveIoGbps ? (srcArr.LiveIoGbps - srcArr.MoveIoGbps) : 0f;
                        float dstFgNow = dstArr.LiveIoGbps > dstArr.MoveIoGbps ? (dstArr.LiveIoGbps - dstArr.MoveIoGbps) : 0f;
                        float srcFg = Math.Max(srcFgNow, srcArr.SmoothedLiveIoGbps);
                        float dstFg = Math.Max(dstFgNow, dstArr.SmoothedLiveIoGbps);

                        float srcHeadroom = Math.Max(0.35f, srcArr.EffectiveIoGbps * 0.68f - srcFg) / srcShares;
                        float dstHeadroom = Math.Max(0.35f, dstArr.EffectiveIoGbps * 0.68f - dstFg) / dstShares;
                        float rawCeiling = Math.Min(perMoveLanGBps, Math.Min(srcHeadroom, dstHeadroom));
                        rate = ext.LastMoveRateGBps > 0.01f
                            ? Math.Min(rawCeiling * 1.05f, ext.LastMoveRateGBps * 0.60f + rawCeiling * 0.40f)
                            : rawCeiling;

                        float deltaGb = rate * dt;
                        ext.LastMoveRateGBps = rate;
                        ext.MoveDoneGb = Math.Min(ext.MoveTotalGb, ext.MoveDoneGb + deltaGb);
                        srcArr.MoveIoGbps += rate;
                        srcArr.BackgroundMoveIoGbps += rate;
                        srcArr.LiveReadIoGbps += rate;
                        srcArr.LiveIoGbps += rate;
                        dstArr.MoveIoGbps += rate;
                        dstArr.BackgroundMoveIoGbps += rate;
                        dstArr.LiveWriteIoGbps += rate;
                        dstArr.LiveIoGbps += rate;
                        net.ActiveLanTrafficGBps += rate;
                        MsrStorageTopologyMath.AccumulateWriteGb(dstArr, ext.MovingToBayMask, deltaGb, allowWriteAmp: true);
                        if (!string.Equals(MsrStorageArrayMath.SanitizePoolName(dstArr.PoolName), MsrStorageArrayMath.SanitizePoolName(srcArr.PoolName), StringComparison.OrdinalIgnoreCase))
                            MsrStorageReplicationService.RecordLogicalPoolWriteGb(net.ScopeId, groupName, dstArr.PoolName, deltaGb);
                    }
                    else
                    {
                        float srcAvail = Math.Max(0.15f, srcArr.EffectiveIoGbps * 0.60f) / srcShares;
                        float dstAvail = Math.Max(0.15f, dstArr.EffectiveIoGbps * 0.60f) / dstShares;
                        rate = Math.Min(srcAvail, Math.Min(dstAvail, perMoveLanGBps));
                        float deltaGb = rate * dt;
                        ext.LastMoveRateGBps = rate;
                        ext.MoveDoneGb = Math.Min(ext.MoveTotalGb, ext.MoveDoneGb + deltaGb);
                        srcArr.MoveIoGbps += rate;
                        srcArr.LiveReadIoGbps += rate;
                        srcArr.LiveIoGbps += rate;
                        dstArr.MoveIoGbps += rate;
                        dstArr.LiveWriteIoGbps += rate;
                        dstArr.LiveIoGbps += rate;
                        net.ActiveLanTrafficGBps += rate;
                        MsrStorageTopologyMath.AccumulateWriteGb(dstArr, ext.MovingToBayMask, deltaGb, allowWriteAmp: true);
                        if (!string.Equals(MsrStorageArrayMath.SanitizePoolName(dstArr.PoolName), MsrStorageArrayMath.SanitizePoolName(srcArr.PoolName), StringComparison.OrdinalIgnoreCase))
                            MsrStorageReplicationService.RecordLogicalPoolWriteGb(net.ScopeId, groupName, dstArr.PoolName, deltaGb);
                    }
                }

                if (ext.MoveDoneGb >= ext.MoveTotalGb - 0.01f)
                {
                    ext.StorageRefId = ext.MovingToStorageRefId;
                    ext.BayMask = ext.MovingToBayMask != 0 ? ext.MovingToBayMask : (byte)0xFF;
                    ext.MovingToStorageRefId = 0L;
                    ext.MovingToBayMask = 0;
                    ext.MoveDoneGb = 0f;
                    ext.MoveTotalGb = 0f;
                    ext.LastMoveRateGBps = 0f;
                    ext.IsBackgroundDrsMove = false;

                    // Guard against Primary == Replica collision or cross-pool stale replicas on move completion
                    if (completedDstArr != null && ext.HasAnyReplica)
                    {
                        bool crossedPools = !string.Equals(
                            MsrStorageArrayMath.SanitizePoolName(completedDstArr.PoolName),
                            MsrStorageArrayMath.SanitizePoolName(srcArr.PoolName),
                            StringComparison.OrdinalIgnoreCase);
                        if (crossedPools)
                        {
                            ext.Replica1StorageRefId = 0L;
                            ext.Replica2StorageRefId = 0L;
                            ext.Replica1BayMask = 0xFF;
                            ext.Replica2BayMask = 0xFF;
                            ext.ReplicaFlags = 0;
                            ext.PrimaryDirtyGb = 0f;
                            ext.Replica1DirtyGb = 0f;
                            ext.Replica2DirtyGb = 0f;
                            ext.OutageGraceSec = MsrStorageHaMirrorMath.HaOutageGraceSec;
                        }
                        else
                        {
                            if (ext.Replica1StorageRefId == ext.StorageRefId)
                            {
                                ext.Replica1StorageRefId = ext.Replica2StorageRefId;
                                ext.Replica1BayMask = ext.Replica2BayMask;
                                ext.Replica1DirtyGb = ext.Replica2DirtyGb;
                                ext.Replica2StorageRefId = 0L;
                                ext.Replica2BayMask = 0xFF;
                                ext.Replica2DirtyGb = 0f;
                                ext.OutageGraceSec = MsrStorageHaMirrorMath.HaOutageGraceSec;
                            }
                            if (ext.Replica2StorageRefId == ext.StorageRefId)
                            {
                                ext.Replica2StorageRefId = 0L;
                                ext.Replica2BayMask = 0xFF;
                                ext.Replica2DirtyGb = 0f;
                                ext.OutageGraceSec = MsrStorageHaMirrorMath.HaOutageGraceSec;
                            }
                        }
                    }

                    srcArr.DrsCooldownSec = Math.Max(srcArr.DrsCooldownSec, MsrStorageDrsEngine.PostMoveCooldownSec);
                    srcArr.DrsHotIoSeconds = 0f;
                    srcArr.DrsHotCapSeconds = 0f;
                    srcArr.DrsHotSeconds = 0f;
                    srcArr.DrsIdleSeconds = 0f;
                    if (completedDstArr != null)
                    {
                        completedDstArr.DrsCooldownSec = Math.Max(completedDstArr.DrsCooldownSec, MsrStorageDrsEngine.PostMoveCooldownSec);
                        completedDstArr.DrsHotIoSeconds = 0f;
                        completedDstArr.DrsHotCapSeconds = 0f;
                        completedDstArr.DrsHotSeconds = 0f;
                        completedDstArr.DrsIdleSeconds = 0f;
                    }
                    anyCompleted = true;
                }
            }

            if (anyCompleted)
            {
                if (extents.Count > 1)
                {
                    // Merge duplicate extents now residing on the same storage server
                    for (int i = extents.Count - 1; i >= 1; i--)
                    {
                        MsrVolumeExtent a = extents[i];
                        if (a.IsMoving || a.NeedsResync) continue;
                        for (int j = 0; j < i; j++)
                        {
                            MsrVolumeExtent b = extents[j];
                            if (b.IsMoving || b.NeedsResync) continue;
                            if (a.StorageRefId == b.StorageRefId)
                            {
                                // Preserve HA replica divergence: if merged slice `a` did not share identical SyncHealthy
                                // replica shelves with `b`, mark `b`'s replica(s) dirty by the merged slice's live GB!
                                if (b.HasAnyReplica)
                                {
                                    float mergedGb = totalOwnerLiveTb > 0.01f
                                        ? MsrStorageArrayMath.ComputeMoveTotalGb(totalOwnerLiveTb * a.ShareWeight)
                                        : 5f;
                                    if (b.Replica1StorageRefId != 0L)
                                    {
                                        bool aHadBRep1 = a.Replica1StorageRefId == b.Replica1StorageRefId || a.Replica2StorageRefId == b.Replica1StorageRefId;
                                        float aRep1Dirty = a.Replica1StorageRefId == b.Replica1StorageRefId ? a.Replica1DirtyGb : a.Replica2DirtyGb;
                                        if (!aHadBRep1)
                                            b.Replica1DirtyGb += mergedGb;
                                        else if (aRep1Dirty > 0.001f)
                                            b.Replica1DirtyGb += aRep1Dirty;
                                        if (b.Replica1DirtyGb > MsrStorageHaMirrorMath.SyncDirtyEpsilonGb)
                                            b.ReplicaFlags |= MsrVolumeExtent.FlagHealing;
                                    }
                                    if (b.Replica2StorageRefId != 0L)
                                    {
                                        bool aHadBRep2 = a.Replica1StorageRefId == b.Replica2StorageRefId || a.Replica2StorageRefId == b.Replica2StorageRefId;
                                        float aRep2Dirty = a.Replica1StorageRefId == b.Replica2StorageRefId ? a.Replica1DirtyGb : a.Replica2DirtyGb;
                                        if (!aHadBRep2)
                                            b.Replica2DirtyGb += mergedGb;
                                        else if (aRep2Dirty > 0.001f)
                                            b.Replica2DirtyGb += aRep2Dirty;
                                        if (b.Replica2DirtyGb > MsrStorageHaMirrorMath.SyncDirtyEpsilonGb)
                                            b.ReplicaFlags |= MsrVolumeExtent.FlagHealing;
                                    }
                                }
                                b.BayMask |= a.BayMask;
                                b.ShareWeight += a.ShareWeight;
                                extents.RemoveAt(i);
                                break;
                            }
                        }
                    }
                    MsrStorageVolumeScheduler.NormalizeShareWeights(extents);
                }
                MsrHypervisorContext.StateRevision++;
            }
        }
    }
}
