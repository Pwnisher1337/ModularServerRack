using System;
using System.Collections.Generic;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Per-contract and R&amp;D Lab LUN placement, reachability validation, live JBOD bay widening,
    /// ephemeral R&amp;D scratch auto-recovery, and Storage vMotion / intra-server JBOD bay evacuation.
    /// Zero heap allocations on steady-state 0.5 s ticks.
    /// </summary>
    internal static class MsrStorageVolumeScheduler
    {
        internal static readonly List<MsrStorageArrayState> CandidateArraysScratch = new List<MsrStorageArrayState>(16);
        internal static readonly List<MsrStorageArrayState> PoolArraysScratch = new List<MsrStorageArrayState>(16);
        internal static readonly List<string> DistinctPoolsScratch = new List<string>(8);
        internal static readonly float[] BayFreeVirtScratch = new float[8];

        public static void ResetScratchState()
        {
            CandidateArraysScratch.Clear();
            PoolArraysScratch.Clear();
            DistinctPoolsScratch.Clear();
            Array.Clear(BayFreeVirtScratch, 0, BayFreeVirtScratch.Length);
            MsrStorageMigrationService.ResetScratchState();
            MsrStorageDrsEngine.ResetScratchState();
            MsrStoragePoolMigrationService.ResetScratchState();
            MsrStorageReplicationService.ResetScratchState();
            MsrStorageHaHealService.ResetScratchState();
        }

        internal static bool ContainsArrayRefId(List<MsrStorageArrayState> arrays, long storageRefId)
        {
            if (arrays == null || storageRefId == 0L) return false;
            for (int i = 0; i < arrays.Count; i++)
            {
                if (arrays[i] != null && arrays[i].StorageRefId == storageRefId)
                    return true;
            }
            return false;
        }

        internal static void ReserveIncomingMoveCapacity(MsrStorageArrayState dstArr, byte dstBayMask, float allocTb, float totalLiveTb, float moveFrac)
        {
            if (dstArr == null) return;
            float writtenSoFar = totalLiveTb * Mathf.Clamp01(moveFrac);
            float remainingTail = Math.Max(0f, totalLiveTb - writtenSoFar);
            dstArr.AllocatedTb += allocTb;
            dstArr.LiveUsedTb += writtenSoFar;
            dstArr.PendingIncomingLiveTb += remainingTail;
            dstArr.HasMovingVolume = true;

            if (dstArr.Mode == MsrRaidMode.Jbod)
            {
                byte mask = dstBayMask != 0 ? dstBayMask : (byte)0xFF;
                float maskCap = GetJbodMaskCapacityTb(dstArr, mask);
                if (maskCap > 0.001f)
                {
                    for (int b = 0; b < 8; b++)
                    {
                        if ((mask & (1 << b)) == 0 || !MsrStorageArrayMath.IsActiveMemberRole(dstArr.BayRoles[b])) continue;
                        float bayCap = MsrStorageArrayMath.GetDriveCapacityTb(dstArr.LastBayTier[b]);
                        float frac = bayCap / maskCap;
                        dstArr.JbodBayAllocatedTb[b] += allocTb * frac;
                        dstArr.JbodBayLiveUsedTb[b] += totalLiveTb * frac;
                    }
                }
            }
        }

        internal static bool IsStorageFencedForMaintenance(long storageRefId)
            => storageRefId != 0L && MsrHypervisorContext.GetHostMaintenanceState(storageRefId) != MsrHostMaintenanceState.Active;

        internal static bool IsStorageQuiescedInMaintenance(long storageRefId)
            => storageRefId != 0L && MsrHypervisorContext.GetHostMaintenanceState(storageRefId) == MsrHostMaintenanceState.InMaintenance;

        public static bool IsContractQuiescedOnMaintenanceStorage(MsrActiveContract c)
        {
            if (c == null || c.VolumeExtents == null || c.VolumeExtents.Count == 0) return false;
            for (int i = 0; i < c.VolumeExtents.Count; i++)
            {
                MsrVolumeExtent ext = c.VolumeExtents[i];
                if (!ext.NeedsResync && IsStorageQuiescedInMaintenance(ext.StorageRefId))
                    return true;
            }
            return false;
        }

        internal static bool IsStorageReachableInGroup(MsrNetworkBucket net, string groupName, long storageRefId, out MsrStorageArrayState arr)
        {
            arr = null;
            if (net == null || storageRefId == 0L || string.IsNullOrEmpty(groupName)) return false;
            MsrStorageArrayState candidate = MsrHypervisorContext.GetStorageArrayState(storageRefId);
            if (candidate == null || !candidate.IsOnlineThisTick)
                return false;
            if (candidate.HasActiveBucketStamp)
            {
                if (candidate.ActiveScopeId == net.ScopeId &&
                    string.Equals(candidate.ActiveGroupName, groupName, StringComparison.OrdinalIgnoreCase))
                {
                    arr = candidate;
                    return true;
                }
                return false;
            }
            if (!net.StorageByGroup.TryGetValue(groupName, out var list) || list == null) return false;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != null && list[i].HostRefId == storageRefId)
                {
                    arr = candidate;
                    return true;
                }
            }
            return false;
        }

        internal static float GetJbodBayFreeVirtualTb(MsrStorageArrayState arr, int bayIdx, float thinRatio)
        {
            if (arr == null || bayIdx < 0 || bayIdx >= 8) return 0f;
            if (!MsrStorageArrayMath.IsActiveMemberRole(arr.BayRoles[bayIdx])) return 0f;
            float capTb = MsrStorageArrayMath.GetDriveCapacityTb(arr.LastBayTier[bayIdx]);
            float virtFree = Math.Max(0f, capTb * thinRatio - arr.JbodBayAllocatedTb[bayIdx]);
            float physFree = Math.Max(0f, capTb - arr.JbodBayLiveUsedTb[bayIdx]);
            return Math.Min(virtFree, physFree * thinRatio);
        }

        internal static float GetJbodMaskFreeVirtualTb(MsrStorageArrayState arr, byte bayMask, float thinRatio)
        {
            float sum = 0f;
            for (int b = 0; b < 8; b++)
            {
                if ((bayMask & (1 << b)) != 0)
                    sum += GetJbodBayFreeVirtualTb(arr, b, thinRatio);
            }
            return sum;
        }

        internal static float GetJbodMaskCapacityTb(MsrStorageArrayState arr, byte bayMask)
            => MsrStorageTopologyMath.GetJbodMaskCapacityTb(arr, bayMask);

        internal static byte SelectJbodBayMask(MsrStorageArrayState arr, float needTb, float thinRatio, byte excludeMask = 0)
        {
            byte mask = 0;
            float gathered = 0f;

            // Compute free TB per eligible bay
            for (int b = 0; b < 8; b++)
            {
                if ((excludeMask & (1 << b)) != 0 || !MsrStorageArrayMath.IsActiveMemberRole(arr.BayRoles[b]))
                    BayFreeVirtScratch[b] = -1f;
                else
                    BayFreeVirtScratch[b] = GetJbodBayFreeVirtualTb(arr, b, thinRatio);
            }

            // Pick minimum subset of highest-free-headroom bays (up to 8)
            while (gathered < needTb - 0.01f)
            {
                int bestBay = -1;
                float bestFree = 0f;
                for (int b = 0; b < 8; b++)
                {
                    if ((mask & (1 << b)) != 0) continue;
                    if (BayFreeVirtScratch[b] > bestFree + 0.001f)
                    {
                        bestFree = BayFreeVirtScratch[b];
                        bestBay = b;
                    }
                }
                if (bestBay < 0) break;
                mask |= (byte)(1 << bestBay);
                gathered += bestFree;
            }

            // Fallback: if all bays are already >=100% thin-allocated, grab healthiest bay(s) so extent binds predictably
            if (mask == 0)
            {
                for (int b = 0; b < 8; b++)
                {
                    if ((excludeMask & (1 << b)) == 0 && MsrStorageArrayMath.IsActiveMemberRole(arr.BayRoles[b]))
                    {
                        mask |= (byte)(1 << b);
                        break;
                    }
                }
            }
            return mask;
        }

        internal static float GetArrayFreeVirtualTb(MsrStorageArrayState arr, float thinRatio)
        {
            if (arr == null || arr.Health == MsrArrayHealth.Offline || arr.Health == MsrArrayHealth.Empty || arr.UsableTb <= 0.01f)
                return 0f;
            return Math.Max(0f, arr.UsableTb * thinRatio - arr.AllocatedTb);
        }

        internal static void ReserveExtentCapacity(MsrStorageArrayState arr, byte bayMask, float allocTb, float liveTb, bool isMoving)
        {
            if (arr == null) return;
            arr.AllocatedTb += allocTb;
            arr.LiveUsedTb += liveTb;
            arr.HostedVolumeCount++;
            if (isMoving) arr.HasMovingVolume = true;

            if (arr.Mode == MsrRaidMode.Jbod)
            {
                float maskCap = GetJbodMaskCapacityTb(arr, bayMask);
                if (maskCap > 0.001f)
                {
                    for (int b = 0; b < 8; b++)
                    {
                        if ((bayMask & (1 << b)) == 0 || !MsrStorageArrayMath.IsActiveMemberRole(arr.BayRoles[b])) continue;
                        float bayCap = MsrStorageArrayMath.GetDriveCapacityTb(arr.LastBayTier[b]);
                        float frac = bayCap / maskCap;
                        arr.JbodBayAllocatedTb[b] += allocTb * frac;
                        arr.JbodBayLiveUsedTb[b] += liveTb * frac;
                    }
                }
            }
        }

        internal static void NormalizeShareWeights(List<MsrVolumeExtent> extents)
        {
            if (extents == null || extents.Count == 0) return;
            if (extents.Count == 1)
            {
                extents[0].ShareWeight = 1.0f;
                return;
            }
            float sum = 0f;
            for (int i = 0; i < extents.Count; i++)
                sum += Math.Max(0f, extents[i].ShareWeight);
            if (sum <= 0.0001f)
            {
                float eq = 1.0f / extents.Count;
                for (int i = 0; i < extents.Count; i++)
                    extents[i].ShareWeight = eq;
                return;
            }
            float inv = 1.0f / sum;
            for (int i = 0; i < extents.Count; i++)
                extents[i].ShareWeight = Math.Max(0f, extents[i].ShareWeight) * inv;
        }

        internal static string NormalizePoolKey(string rawPoolName)
        {
            return MsrStorageArrayMath.SanitizePoolName(rawPoolName);
        }

        internal static string SelectBestPoolKeyForWorkload(
            List<MsrStorageArrayState> allClusterArrays,
            string preferredPoolName,
            float needTb,
            float liveTb,
            float estIoGbps,
            float effThin,
            MsrHostingPathKind preferredPath,
            bool preferJbodForRd,
            long scopeId = 0L,
            string groupName = null)
        {
            if (allClusterArrays == null || allClusterArrays.Count == 0)
                return string.Empty;

            // 1. Honor explicit contract pool preference ("Default" or custom pool name) whenever that pool has healthy servers
            if (!string.IsNullOrWhiteSpace(preferredPoolName))
            {
                string wantKey = NormalizePoolKey(preferredPoolName);
                for (int i = 0; i < allClusterArrays.Count; i++)
                {
                    if (string.Equals(NormalizePoolKey(allClusterArrays[i].PoolName), wantKey, StringComparison.OrdinalIgnoreCase))
                        return wantKey;
                }
            }

            // 2. Collect distinct pools active in this cluster
            DistinctPoolsScratch.Clear();
            for (int i = 0; i < allClusterArrays.Count; i++)
            {
                string pk = NormalizePoolKey(allClusterArrays[i].PoolName);
                bool exists = false;
                for (int j = 0; j < DistinctPoolsScratch.Count; j++)
                {
                    if (string.Equals(DistinctPoolsScratch[j], pk, StringComparison.OrdinalIgnoreCase))
                    {
                        exists = true;
                        break;
                    }
                }
                if (!exists)
                    DistinctPoolsScratch.Add(pk);
            }

            if (DistinctPoolsScratch.Count <= 1)
                return DistinctPoolsScratch.Count == 1 ? DistinctPoolsScratch[0] : string.Empty;

            // 3. Score each SAN Pool by aggregate headroom, zero-lag I/O envelope, and RAID/Tier workload affinity
            string bestPool = DistinctPoolsScratch[0];
            float bestScore = float.MinValue;
            float reqSafeIo = Math.Max(0.15f, estIoGbps);

            for (int p = 0; p < DistinctPoolsScratch.Count; p++)
            {
                string pk = DistinctPoolsScratch[p];
                float sumFreeVirt = 0f;
                float sumFreePhys = 0f;
                float sumFreeSafeIo = 0f;
                float affSum = 0f;
                int srvCnt = 0;

                for (int i = 0; i < allClusterArrays.Count; i++)
                {
                    MsrStorageArrayState a = allClusterArrays[i];
                    if (!string.Equals(NormalizePoolKey(a.PoolName), pk, StringComparison.OrdinalIgnoreCase))
                        continue;
                    srvCnt++;
                    sumFreeVirt += Math.Max(0f, a.UsableTb * effThin - a.AllocatedTb);
                    sumFreePhys += Math.Max(0f, a.UsableTb * MsrStorageArrayMath.SafeConsolidatePhysFrac - a.LiveUsedTb);
                    sumFreeSafeIo += Math.Max(0f, a.EffectiveIoGbps * MsrStorageArrayMath.SafeConsolidateIoFrac - MsrStoragePlacementMath.GetObservedArrayLiveIoGbps(a));
                    affSum += MsrStoragePlacementMath.ScoreArrayPathAffinity(a, preferredPath, preferJbodForRd);
                }

                if (srvCnt == 0) continue;
                float avgAff = affSum / srvCnt;
                float score = avgAff + Math.Min(60f, sumFreeSafeIo * 2.5f) + Math.Min(40f, sumFreeVirt * 0.15f);
                if (sumFreeVirt >= needTb - 0.05f && (liveTb <= 0.01f || sumFreePhys >= liveTb - 0.05f))
                    score += 150f;
                if (sumFreeSafeIo >= reqSafeIo - 0.05f)
                    score += 120f;
                // Stage 2 Auto-zpool protection: dedicated Replica/Backup pools take -500 score so Auto workloads stay on Primary pools
                if (!string.IsNullOrEmpty(groupName) && MsrHypervisorContext.IsPoolReplicaTarget(scopeId, groupName, pk))
                    score -= 500f;

                if (score > bestScore)
                {
                    bestScore = score;
                    bestPool = pk;
                }
            }

            return bestPool;
        }

        /// <summary>
        /// Binds LUN extent(s) onto healthy online Storage Servers in the target SAN Pool of the specified group,
        /// obeying that Pool's <see cref="MsrPlacementPolicy"/> (Balanced wide striping vs Consolidated 70% zero-lag packing).
        /// </summary>
        public static bool BindExtentsForGroup(
            List<MsrVolumeExtent> dst,
            List<IMsrStorageHost> groupStorage,
            float requiredTb,
            float thinRatio,
            float liveTb = 0f,
            bool reserveImmediately = true,
            long excludeStorageRefId = 0L,
            MsrHostingPathKind preferredPath = MsrHostingPathKind.CloudVms,
            bool preferJbodForRd = false,
            long scopeId = 0L,
            string groupName = null,
            string preferredPoolName = null,
            float estIoGbps = 0.5f,
            int placementSeed = 0)
        {
            if (dst == null) return false;
            dst.Clear();
            if (groupStorage == null || groupStorage.Count == 0) return false;

            float effThin = MsrHypervisorContext.NormalizeSanThinRatio(thinRatio);
            float needTb = Math.Max(0.1f, requiredTb);

            CandidateArraysScratch.Clear();
            string inferredGroup = groupName;
            long inferredScope = scopeId;
            for (int i = 0; i < groupStorage.Count; i++)
            {
                if (!(groupStorage[i] is MsrStorageServer srv) || srv.IsBeingDestroyed) continue;
                if (srv.ReferenceId == excludeStorageRefId) continue;
                if (IsStorageFencedForMaintenance(srv.ReferenceId)) continue;
                if (string.IsNullOrEmpty(inferredGroup))
                    inferredGroup = MsrServerGroups.SanitizeGroupName(srv.GroupName);
                if (inferredScope <= 0L && srv.TryGetMountedRack(out MsrRack12U r) && r != null)
                    inferredScope = MsrHypervisorContext.GetNetworkScopeId(r.DataCableNetwork, r);
                MsrStorageArrayState arr = MsrHypervisorContext.GetOrCreateStorageArray(srv.ReferenceId);
                if (arr == null || arr.Health == MsrArrayHealth.Offline || arr.Health == MsrArrayHealth.Empty || arr.UsableTb <= 0.01f)
                    continue;
                CandidateArraysScratch.Add(arr);
            }
            if (CandidateArraysScratch.Count == 0) return false;

            string chosenPoolKey = SelectBestPoolKeyForWorkload(
                CandidateArraysScratch, preferredPoolName, needTb, liveTb, estIoGbps, effThin, preferredPath, preferJbodForRd,
                inferredScope, inferredGroup);

            PoolArraysScratch.Clear();
            for (int i = 0; i < CandidateArraysScratch.Count; i++)
            {
                if (string.Equals(NormalizePoolKey(CandidateArraysScratch[i].PoolName), chosenPoolKey, StringComparison.OrdinalIgnoreCase))
                    PoolArraysScratch.Add(CandidateArraysScratch[i]);
            }
            if (PoolArraysScratch.Count == 0)
            {
                for (int i = 0; i < CandidateArraysScratch.Count; i++)
                    PoolArraysScratch.Add(CandidateArraysScratch[i]);
            }

            MsrPlacementPolicy poolPolicy = !string.IsNullOrEmpty(inferredGroup)
                ? MsrHypervisorContext.GetStoragePoolPolicy(inferredScope, inferredGroup, chosenPoolKey)
                : MsrPlacementPolicy.Balanced;

            if (MsrStoragePlacementMath.BindExtentsForPoolPolicy(
                    dst, PoolArraysScratch, poolPolicy, needTb, liveTb, estIoGbps, effThin, preferredPath, preferJbodForRd, placementSeed))
            {
                for (int i = 0; i < dst.Count; i++)
                {
                    MsrVolumeExtent ext = dst[i];
                    MsrStorageArrayState pick = MsrHypervisorContext.GetStorageArrayState(ext.StorageRefId);
                    if (pick == null) continue;
                    float extAlloc = needTb * ext.ShareWeight;
                    float extLive = liveTb * ext.ShareWeight;
                    float extIo = estIoGbps * ext.ShareWeight;
                    ext.BayMask = pick.Mode == MsrRaidMode.Jbod
                        ? (preferJbodForRd
                            ? MsrStorageTopologyMath.WidenJbodBayMaskForRd(pick, 0, Math.Max(0.5f, extLive), extIo)
                            : SelectJbodBayMask(pick, Math.Max(extAlloc, extLive), effThin))
                        : (byte)0xFF;
                    if (reserveImmediately)
                        ReserveExtentCapacity(pick, ext.BayMask, extAlloc, extLive, isMoving: false);
                }
                return true;
            }

            // Fallback: if target pool is thin-oversubscribed with no free virtual TB, bind onto highest-usable array in pool
            MsrStorageArrayState fallback = PoolArraysScratch[0];
            for (int i = 1; i < PoolArraysScratch.Count; i++)
                if (PoolArraysScratch[i].UsableTb > fallback.UsableTb)
                    fallback = PoolArraysScratch[i];
            byte mask = fallback.Mode == MsrRaidMode.Jbod
                ? SelectJbodBayMask(fallback, needTb, effThin)
                : (byte)0xFF;
            dst.Add(new MsrVolumeExtent
            {
                StorageRefId = fallback.StorageRefId,
                BayMask = mask,
                ShareWeight = 1.0f
            });
            if (reserveImmediately)
                ReserveExtentCapacity(fallback, mask, needTb, liveTb, isMoving: false);
            return true;
        }

        public static void BindContractExtentsFromSnapshotGroup(MsrActiveContract c, long scopeId, string groupName, bool isMigrationDest)
        {
            if (c == null || string.IsNullOrEmpty(groupName)) return;
            float thinRatio = MsrHypervisorContext.GetGroupSanThinRatio(scopeId, groupName);
            List<MsrVolumeExtent> targetList = isMigrationDest ? c.MigrationDestExtents : c.VolumeExtents;
            targetList.Clear();

            var groupStorage = new List<IMsrStorageHost>(8);
            foreach (var kv in MsrHypervisorContext.StorageServerByRefId)
            {
                MsrStorageServer srv = kv.Value;
                if (srv == null || srv.IsBeingDestroyed) continue;
                if (!string.Equals(MsrServerGroups.SanitizeGroupName(srv.GroupName), groupName, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (srv.TryGetMountedRack(out MsrRack12U rack) && rack != null && rack.IsEffectivelyOnline)
                {
                    long rScope = MsrHypervisorContext.GetNetworkScopeId(rack.DataCableNetwork, rack);
                    if (scopeId <= 0L || rScope == scopeId)
                        groupStorage.Add(srv);
                }
            }

            if (groupStorage.Count == 0)
            {
                // Also scan live racks if called from UI/RPC outside a sim tick
                foreach (MsrRack12U rack in MsrRack12U.ActiveRacks)
                {
                    if (rack == null || rack.IsBeingDestroyed || rack.IsCursor || !rack.IsEffectivelyOnline) continue;
                    long rScope = MsrHypervisorContext.GetNetworkScopeId(rack.DataCableNetwork, rack);
                    if (scopeId > 0L && rScope != scopeId) continue;
                    var structs = rack.RailBoard?.Structures;
                    if (structs == null) continue;
                    for (int i = 0; i < structs.Count; i++)
                    {
                        if (structs[i] is MsrStorageServer srv && !srv.IsBeingDestroyed &&
                            string.Equals(MsrServerGroups.SanitizeGroupName(srv.GroupName), groupName, StringComparison.OrdinalIgnoreCase))
                        {
                            groupStorage.Add(srv);
                        }
                    }
                }
            }

            if (groupStorage.Count > 0)
            {
                // Ensure each array has current capacity computed before binding
                for (int i = 0; i < groupStorage.Count; i++)
                {
                    if (groupStorage[i] is MsrStorageServer srv)
                        MsrStorageArrayService.EnsureArrayEvaluatedForCommand(srv);
                }
                float placeLiveTb = Math.Max(0.1f, c.TotalLiveStorageTb);
                BindExtentsForGroup(
                    targetList,
                    groupStorage,
                    Math.Max(0.1f, c.TotalStorageTb),
                    thinRatio,
                    liveTb: placeLiveTb,
                    reserveImmediately: !isMigrationDest,
                    preferredPath: c.Path,
                    scopeId: scopeId,
                    groupName: groupName,
                    preferredPoolName: isMigrationDest ? c.MigratingToPool : c.PreferredStoragePool,
                    estIoGbps: Math.Max(0.25f, c.TotalStorageIoGbps),
                    placementSeed: c.ContractId);
                if (isMigrationDest)
                {
                    float curMigLive = c.TotalLiveStorageTb * c.MigrationFraction;
                    for (int i = 0; i < targetList.Count; i++)
                    {
                        MsrStorageArrayState dstArr = MsrHypervisorContext.GetStorageArrayState(targetList[i].StorageRefId);
                        if (dstArr != null)
                            ReserveExtentCapacity(dstArr, targetList[i].BayMask, c.TotalStorageTb * targetList[i].ShareWeight, curMigLive * targetList[i].ShareWeight, isMoving: true);
                    }
                }
            }
        }

        internal static MsrStorageServer FindLiveStorageServer(long refId)
        {
            if (MsrHypervisorContext.StorageServerByRefId.TryGetValue(refId, out MsrStorageServer cached) &&
                cached != null && !cached.IsBeingDestroyed)
                return cached;

            foreach (MsrRack12U rack in MsrRack12U.ActiveRacks)
            {
                if (rack == null || rack.IsBeingDestroyed || rack.IsCursor) continue;
                var structs = rack.RailBoard?.Structures;
                if (structs == null) continue;
                for (int i = 0; i < structs.Count; i++)
                {
                    if (structs[i] is MsrStorageServer srv && !srv.IsBeingDestroyed && srv.ReferenceId == refId)
                        return srv;
                }
            }
            return null;
        }
    }
}
