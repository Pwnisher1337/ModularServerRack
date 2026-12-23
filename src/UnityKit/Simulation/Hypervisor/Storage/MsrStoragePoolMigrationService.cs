using System;
using System.Collections.Generic;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Inter-pool ZVOL migrations: full zpool-to-zpool draining and individual contract / R&amp;D Lab pool reassignment.
    /// </summary>
    internal static class MsrStoragePoolMigrationService
    {
        private static readonly List<MsrVolumeExtent> _movingSrcExtentsScratch = new List<MsrVolumeExtent>(16);
        private static readonly List<MsrVolumeExtent> _keptPoolExtentsScratch = new List<MsrVolumeExtent>(16);
        private static readonly List<MsrVolumeExtent> _plannedDestExtentsScratch = new List<MsrVolumeExtent>(16);

        internal static void ResetScratchState()
        {
            _movingSrcExtentsScratch.Clear();
            _keptPoolExtentsScratch.Clear();
            _plannedDestExtentsScratch.Clear();
        }

        internal static bool TryDrainStoragePoolToPool(
            long scopeId,
            string cleanGroup,
            string rawSrcPool,
            string rawDstPool,
            out string feedback)
        {
            if (string.IsNullOrEmpty(cleanGroup))
            {
                feedback = "Invalid cluster name.";
                return false;
            }

            string srcKey = MsrStorageVolumeScheduler.NormalizePoolKey(rawSrcPool);
            string dstKey = MsrStorageVolumeScheduler.NormalizePoolKey(rawDstPool);
            string srcDisp = MsrStorageArrayMath.FormatPoolDisplayName(srcKey);
            string dstDisp = MsrStorageArrayMath.FormatPoolDisplayName(dstKey);

            if (string.Equals(srcKey, dstKey, StringComparison.OrdinalIgnoreCase))
            {
                feedback = $"Choose a different destination zpool than '{srcDisp}'.";
                return false;
            }

            // Collect destination zpool active healthy VDEVs and scope rack IDs so multi-site clusters never collide
            var scopeRackIds = scopeId > 0L ? new HashSet<long>() : null;
            MsrStoragePoolRedundancyMode dstRedMode = MsrHypervisorContext.GetStoragePoolRedundancyMode(scopeId, cleanGroup, dstKey);
            int dstRf = MsrStorageHaMirrorMath.GetReplicationFactor(dstRedMode);
            int dstActiveCount = 0;
            float dstFreePhysTb = 0f;
            float dstFreeSum = 0f, dstFreeMax1 = 0f, dstFreeMax2 = 0f;
            foreach (MsrRack12U rack in MsrRack12U.ActiveRacks)
            {
                if (rack == null || rack.IsBeingDestroyed || rack.IsCursor) continue;
                long rScope = MsrHypervisorContext.GetNetworkScopeId(rack.DataCableNetwork, rack);
                if (scopeId > 0L && rScope != scopeId) continue;
                scopeRackIds?.Add(rack.ReferenceId);
                if (!rack.IsEffectivelyOnline || rack.RailBoard?.Structures == null) continue;
                var structs = rack.RailBoard.Structures;
                for (int i = 0; i < structs.Count; i++)
                {
                    if (!(structs[i] is MsrStorageServer srv) || srv.IsBeingDestroyed) continue;
                    if (MsrStorageVolumeScheduler.IsStorageFencedForMaintenance(srv.ReferenceId)) continue;
                    if (!string.Equals(MsrServerGroups.SanitizeGroupName(srv.GroupName), cleanGroup, StringComparison.OrdinalIgnoreCase))
                        continue;
                    MsrStorageArrayService.EnsureArrayEvaluatedForCommand(srv);
                    MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(srv.ReferenceId);
                    if (arr != null && arr.Health != MsrArrayHealth.Offline && arr.Health != MsrArrayHealth.Empty && arr.UsableTb > 0.01f &&
                        string.Equals(MsrStorageVolumeScheduler.NormalizePoolKey(arr.PoolName), dstKey, StringComparison.OrdinalIgnoreCase))
                    {
                        dstActiveCount++;
                        float f = Math.Max(0f, arr.UsableTb * 0.98f - (arr.LiveUsedTb + arr.PendingIncomingLiveTb));
                        dstFreeSum += f;
                        if (f >= dstFreeMax1) { dstFreeMax2 = dstFreeMax1; dstFreeMax1 = f; }
                        else if (f > dstFreeMax2) { dstFreeMax2 = f; }
                    }
                }
            }
            dstFreePhysTb = dstRf >= 2
                ? MsrStorageHaMirrorMath.ComputePoolEffectiveUsableTb(dstFreeSum, dstFreeMax1, dstFreeMax2, dstActiveCount, dstRedMode)
                : dstFreeSum;

            if (dstActiveCount < dstRf)
            {
                feedback = dstRf >= 2
                    ? $"Cannot migrate '{srcDisp}' -> '{dstDisp}': '{dstDisp}' ({MsrStorageHaMirrorMath.FormatRedundancyModeShort(dstRedMode)}) needs at least {dstRf} active healthy VDEVs (has {dstActiveCount})."
                    : $"Cannot migrate '{srcDisp}' -> '{dstDisp}': '{dstDisp}' has no active healthy VDEVs.";
                return false;
            }

            // Identify every contract in this cluster/site with extents on (or moving into) srcKey, or pinned to srcKey
            var contractIdsToMove = new List<int>(8);
            float totalMoveLiveTb = 0f;
            for (int ci = 0; ci < MsrHypervisorContext.ActiveContracts.Count; ci++)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[ci];
                if (c == null || c.Phase == MsrContractPhase.Completed || c.Phase == MsrContractPhase.Failed || c.Phase == MsrContractPhase.Migrating)
                    continue;
                if (!string.Equals(MsrServerGroups.SanitizeGroupName(c.GroupName), cleanGroup, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (scopeRackIds != null && c.AnchorRackRefId != 0L && !scopeRackIds.Contains(c.AnchorRackRefId))
                    continue;

                bool touchesSrc = !string.IsNullOrWhiteSpace(c.PreferredStoragePool) &&
                                  string.Equals(MsrStorageVolumeScheduler.NormalizePoolKey(c.PreferredStoragePool), srcKey, StringComparison.OrdinalIgnoreCase);
                float contractNonDstWeight = 0f;
                for (int ei = 0; ei < c.VolumeExtents.Count; ei++)
                {
                    MsrVolumeExtent ext = c.VolumeExtents[ei];
                    MsrStorageArrayState curArr = MsrHypervisorContext.GetStorageArrayState(ext.StorageRefId);
                    string curPool = curArr != null ? MsrStorageVolumeScheduler.NormalizePoolKey(curArr.PoolName) : null;
                    MsrStorageArrayState midDst = ext.IsMoving ? MsrHypervisorContext.GetStorageArrayState(ext.MovingToStorageRefId) : null;
                    string midPool = midDst != null ? MsrStorageVolumeScheduler.NormalizePoolKey(midDst.PoolName) : null;

                    if ((curPool != null && string.Equals(curPool, srcKey, StringComparison.OrdinalIgnoreCase)) ||
                        (midPool != null && string.Equals(midPool, srcKey, StringComparison.OrdinalIgnoreCase)))
                    {
                        touchesSrc = true;
                    }

                    if (!ext.NeedsResync)
                    {
                        bool alreadyInOrHeadedToDst =
                            (curPool != null && string.Equals(curPool, dstKey, StringComparison.OrdinalIgnoreCase) && !ext.IsMoving) ||
                            (midPool != null && string.Equals(midPool, dstKey, StringComparison.OrdinalIgnoreCase));
                        if (!alreadyInOrHeadedToDst)
                            contractNonDstWeight += ext.ShareWeight;
                    }
                }

                if (touchesSrc)
                {
                    contractIdsToMove.Add(c.ContractId);
                    totalMoveLiveTb += c.TotalLiveStorageTb * Math.Min(1f, contractNonDstWeight);
                }
            }

            // Check R&D Lab scratch dataset on this cluster
            string curRdPool = MsrHypervisorContext.GetGroupRdStoragePool(scopeId, cleanGroup);
            bool rdTouchesSrc = !string.IsNullOrWhiteSpace(curRdPool) &&
                                string.Equals(MsrStorageVolumeScheduler.NormalizePoolKey(curRdPool), srcKey, StringComparison.OrdinalIgnoreCase);
            string scopedKey = MsrHypervisorContext.MakeScopedGroupKey(scopeId, cleanGroup);
            float rdUsedTb = MsrResearchEngine.GetGroupRdStorageUsedTb(scopeId, cleanGroup);
            if (!string.IsNullOrEmpty(scopedKey) && rdUsedTb > 0.01f &&
                MsrHypervisorContext.RdVolumeExtentsByGroup.TryGetValue(scopedKey, out List<MsrVolumeExtent> rdExts) &&
                rdExts != null)
            {
                float rdNonDstWeight = 0f;
                for (int ei = 0; ei < rdExts.Count; ei++)
                {
                    MsrVolumeExtent ext = rdExts[ei];
                    MsrStorageArrayState curArr = MsrHypervisorContext.GetStorageArrayState(ext.StorageRefId);
                    string curPool = curArr != null ? MsrStorageVolumeScheduler.NormalizePoolKey(curArr.PoolName) : null;
                    MsrStorageArrayState midDst = ext.IsMoving ? MsrHypervisorContext.GetStorageArrayState(ext.MovingToStorageRefId) : null;
                    string midPool = midDst != null ? MsrStorageVolumeScheduler.NormalizePoolKey(midDst.PoolName) : null;

                    if ((curPool != null && string.Equals(curPool, srcKey, StringComparison.OrdinalIgnoreCase)) ||
                        (midPool != null && string.Equals(midPool, srcKey, StringComparison.OrdinalIgnoreCase)))
                    {
                        rdTouchesSrc = true;
                    }

                    bool alreadyInOrHeadedToDst =
                        (curPool != null && string.Equals(curPool, dstKey, StringComparison.OrdinalIgnoreCase) && !ext.IsMoving) ||
                        (midPool != null && string.Equals(midPool, dstKey, StringComparison.OrdinalIgnoreCase));
                    if (!alreadyInOrHeadedToDst)
                        rdNonDstWeight += ext.ShareWeight;
                }
                if (rdTouchesSrc)
                    totalMoveLiveTb += rdUsedTb * Math.Min(1f, rdNonDstWeight);
            }

            if (contractIdsToMove.Count == 0 && !rdTouchesSrc)
            {
                feedback = $"'{srcDisp}' has no ZVOL datasets or workloads to drain.";
                return false;
            }

            if (totalMoveLiveTb > 0.05f && dstFreePhysTb < totalMoveLiveTb - 0.05f)
            {
                feedback = $"Cannot drain '{srcDisp}' -> '{dstDisp}': need {MsrHardwareSpecs.FormatStorageTb(totalMoveLiveTb)} physical space, but '{dstDisp}' only has {MsrHardwareSpecs.FormatStorageTb(dstFreePhysTb)} free.";
                return false;
            }

            // Execute atomic pool drain: repin & start parallel live ZFS send/recv for every affected workload
            string dstStored = string.IsNullOrEmpty(dstKey) ? "Default" : dstKey;
            int movedContracts = 0;
            for (int i = 0; i < contractIdsToMove.Count; i++)
            {
                if (TrySetContractStoragePool(scopeId, contractIdsToMove[i], dstStored, out _))
                    movedContracts++;
            }

            bool movedRd = false;
            if (rdTouchesSrc)
                movedRd = TrySetRdStoragePool(scopeId, cleanGroup, dstStored, out _);

            if (movedContracts == 0 && !movedRd)
            {
                feedback = $"Could not start drain from '{srcDisp}' -> '{dstDisp}'.";
                return false;
            }

            string what = movedContracts > 0 && movedRd
                ? $"{movedContracts} contract(s) + R&D dataset"
                : movedContracts > 0
                    ? $"{movedContracts} contract ZVOL(s)"
                    : "R&D scratch dataset";
            feedback = $"Draining '{srcDisp}' -> '{dstDisp}': migrating {what} ({MsrHardwareSpecs.FormatStorageTb(totalMoveLiveTb)}) across {dstActiveCount} active VDEV(s).";
            return true;
        }

        internal static bool TrySetContractStoragePool(long scopeId, int contractId, string rawPoolName, out string feedback)
        {
            MsrActiveContract target = null;
            for (int i = 0; i < MsrHypervisorContext.ActiveContracts.Count; i++)
            {
                if (MsrHypervisorContext.ActiveContracts[i].ContractId == contractId)
                {
                    target = MsrHypervisorContext.ActiveContracts[i];
                    break;
                }
            }
            if (target == null)
            {
                feedback = "Contract not found.";
                return false;
            }

            bool isAuto = string.IsNullOrWhiteSpace(rawPoolName) || string.Equals(rawPoolName.Trim(), "Auto", StringComparison.OrdinalIgnoreCase);
            string prefStored = isAuto
                ? string.Empty
                : (MsrStorageArrayMath.IsDefaultPoolName(rawPoolName) ? "Default" : MsrStorageArrayMath.SanitizePoolName(rawPoolName));
            target.PreferredStoragePool = prefStored;

            if (isAuto)
            {
                MsrHypervisorContext.StateRevision++;
                MsrHypervisorContext.RequestImmediateNetworkSync();
                feedback = $"'{target.Title}' set to Auto zpool selection.";
                return true;
            }

            string wantPoolKey = MsrStorageVolumeScheduler.NormalizePoolKey(prefStored);
            string dispPool = MsrStorageArrayMath.FormatPoolDisplayName(wantPoolKey);

            // Collect healthy destination servers in wantPoolKey inside target.GroupName
            MsrStorageVolumeScheduler.PoolArraysScratch.Clear();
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
                    if (!string.Equals(MsrServerGroups.SanitizeGroupName(srv.GroupName), target.GroupName, StringComparison.OrdinalIgnoreCase))
                        continue;
                    MsrStorageArrayService.EnsureArrayEvaluatedForCommand(srv);
                    MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(srv.ReferenceId);
                    if (arr != null && arr.Health != MsrArrayHealth.Offline && arr.Health != MsrArrayHealth.Empty && arr.UsableTb > 0.01f &&
                        string.Equals(MsrStorageVolumeScheduler.NormalizePoolKey(arr.PoolName), wantPoolKey, StringComparison.OrdinalIgnoreCase))
                    {
                        MsrStorageVolumeScheduler.PoolArraysScratch.Add(arr);
                    }
                }
            }

            if (MsrStorageVolumeScheduler.PoolArraysScratch.Count == 0)
            {
                MsrHypervisorContext.StateRevision++;
                MsrHypervisorContext.RequestImmediateNetworkSync();
                feedback = $"Pinned '{target.Title}' to '{dispPool}' (assign online Storage Servers to '{dispPool}' to migrate).";
                return true;
            }

            float thinRatio = MsrHypervisorContext.NormalizeSanThinRatio(
                MsrHypervisorContext.GetGroupSanThinRatio(scopeId, target.GroupName));
            MsrPlacementPolicy poolPolicy = MsrHypervisorContext.GetStoragePoolPolicy(scopeId, target.GroupName, wantPoolKey);

            // Partition current extents into stationary/already-in-pool vs extents needing migration into wantPoolKey
            _keptPoolExtentsScratch.Clear();
            _movingSrcExtentsScratch.Clear();
            float movingWeight = 0f;

            for (int ei = 0; ei < target.VolumeExtents.Count; ei++)
            {
                MsrVolumeExtent ext = target.VolumeExtents[ei];
                if (ext.NeedsResync)
                {
                    _keptPoolExtentsScratch.Add(ext);
                    continue;
                }

                // If extent was mid-flight toward another pool, cancel the old move back to its current host so we can re-route cleanly
                if (ext.IsMoving)
                {
                    MsrStorageArrayState midDst = MsrHypervisorContext.GetStorageArrayState(ext.MovingToStorageRefId);
                    if (midDst != null && string.Equals(MsrStorageVolumeScheduler.NormalizePoolKey(midDst.PoolName), wantPoolKey, StringComparison.OrdinalIgnoreCase))
                    {
                        _keptPoolExtentsScratch.Add(ext);
                        continue;
                    }
                    ext.MovingToStorageRefId = 0L;
                    ext.MovingToBayMask = 0;
                    ext.MoveDoneGb = 0f;
                    ext.MoveTotalGb = 0f;
                    ext.LastMoveRateGBps = 0f;
                    ext.IsBackgroundDrsMove = false;
                }

                MsrStorageArrayState curArr = MsrHypervisorContext.GetStorageArrayState(ext.StorageRefId);
                if (curArr != null && string.Equals(MsrStorageVolumeScheduler.NormalizePoolKey(curArr.PoolName), wantPoolKey, StringComparison.OrdinalIgnoreCase))
                {
                    _keptPoolExtentsScratch.Add(ext);
                }
                else
                {
                    _movingSrcExtentsScratch.Add(ext);
                    movingWeight += ext.ShareWeight;
                }
            }

            if (_movingSrcExtentsScratch.Count == 0 || movingWeight <= 0.0001f)
            {
                MsrHypervisorContext.StateRevision++;
                MsrHypervisorContext.RequestImmediateNetworkSync();
                feedback = $"'{target.Title}' bound to ZFS Pool '{dispPool}'.";
                return true;
            }

            // Plan final multi-server target distribution directly (Balanced wide stripe or Consolidated zero-lag pack)
            // so all slices move in ONE parallel pass with zero sequential re-splitting cascade afterward!
            float needAlloc = Math.Max(0.1f, target.TotalStorageTb * movingWeight);
            float needLive = Math.Max(0.05f, target.TotalLiveStorageTb * movingWeight);
            float estIo = Math.Max(0.25f, Math.Max(target.TotalLiveStorageIoGbps, target.TotalStorageIoGbps * 0.65f) * movingWeight);

            _plannedDestExtentsScratch.Clear();
            bool plannedOk = MsrStoragePlacementMath.BindExtentsForPoolPolicy(
                _plannedDestExtentsScratch,
                MsrStorageVolumeScheduler.PoolArraysScratch,
                poolPolicy,
                needAlloc,
                needLive,
                estIo,
                thinRatio,
                target.Path,
                preferJbodForRd: false,
                placementSeed: target.ContractId);

            // Elastic Physical-Safe Maintenance Fallback: if 1:1 Thick virtual reservation is tight while sibling pools
            // are in Maintenance Mode, still allow moving/striping into wantPoolKey whenever real physical SSD room fits!
            if (!plannedOk || _plannedDestExtentsScratch.Count == 0)
            {
                float sumPoolFreePhys = 0f;
                for (int i = 0; i < MsrStorageVolumeScheduler.PoolArraysScratch.Count; i++)
                {
                    MsrStorageArrayState a = MsrStorageVolumeScheduler.PoolArraysScratch[i];
                    if (a != null && !a.IsSanFull && a.Health != MsrArrayHealth.Offline)
                        sumPoolFreePhys += Math.Max(0f, a.UsableTb * 0.95f - (a.LiveUsedTb + a.PendingIncomingLiveTb));
                }

                if (sumPoolFreePhys >= needLive - 0.05f && sumPoolFreePhys > 0.1f)
                {
                    _plannedDestExtentsScratch.Clear();
                    plannedOk = MsrStoragePlacementMath.BindExtentsForPoolPolicy(
                        _plannedDestExtentsScratch,
                        MsrStorageVolumeScheduler.PoolArraysScratch,
                        poolPolicy,
                        needAlloc,
                        needLive,
                        estIo,
                        Math.Max(thinRatio, 8.0f),
                        target.Path,
                        preferJbodForRd: false,
                        placementSeed: target.ContractId);

                    if (!plannedOk || _plannedDestExtentsScratch.Count == 0)
                    {
                        _plannedDestExtentsScratch.Clear();
                        for (int i = 0; i < MsrStorageVolumeScheduler.PoolArraysScratch.Count; i++)
                        {
                            MsrStorageArrayState a = MsrStorageVolumeScheduler.PoolArraysScratch[i];
                            if (a == null || a.IsSanFull || a.Health == MsrArrayHealth.Offline) continue;
                            float freePhys = Math.Max(0f, a.UsableTb * 0.95f - (a.LiveUsedTb + a.PendingIncomingLiveTb));
                            if (freePhys <= 0.1f) continue;
                            _plannedDestExtentsScratch.Add(new MsrVolumeExtent
                            {
                                StorageRefId = a.StorageRefId,
                                BayMask = 0xFF,
                                ShareWeight = freePhys / sumPoolFreePhys
                            });
                        }
                        MsrStorageVolumeScheduler.NormalizeShareWeights(_plannedDestExtentsScratch);
                        plannedOk = _plannedDestExtentsScratch.Count > 0;
                    }
                }
            }

            int queued = 0;
            if (plannedOk && _plannedDestExtentsScratch.Count > 0)
            {
                target.VolumeExtents.Clear();
                for (int i = 0; i < _keptPoolExtentsScratch.Count; i++)
                    target.VolumeExtents.Add(_keptPoolExtentsScratch[i]);

                int si = 0;
                int di = 0;
                float remSrcW = _movingSrcExtentsScratch[0].ShareWeight;
                float remDstW = _plannedDestExtentsScratch[0].ShareWeight * movingWeight;

                while (si < _movingSrcExtentsScratch.Count && di < _plannedDestExtentsScratch.Count)
                {
                    float sliceW = Math.Min(remSrcW, remDstW);
                    if (sliceW > 0.0001f)
                    {
                        MsrVolumeExtent srcE = _movingSrcExtentsScratch[si];
                        MsrVolumeExtent dstPlan = _plannedDestExtentsScratch[di];
                        MsrStorageArrayState dstArr = MsrHypervisorContext.GetStorageArrayState(dstPlan.StorageRefId);
                        float sliceAlloc = Math.Max(0.05f, target.TotalStorageTb * sliceW);
                        float sliceLive = Math.Max(0.05f, target.TotalLiveStorageTb * sliceW);
                        byte dstMask = dstArr != null && dstArr.Mode == MsrRaidMode.Jbod
                            ? MsrStorageVolumeScheduler.SelectJbodBayMask(dstArr, Math.Max(sliceAlloc, sliceLive), thinRatio)
                            : (byte)0xFF;

                        bool keepR1 = srcE.Replica1StorageRefId != 0L && srcE.Replica1StorageRefId != dstPlan.StorageRefId;
                        bool keepR2 = srcE.Replica2StorageRefId != 0L && srcE.Replica2StorageRefId != dstPlan.StorageRefId;
                        target.VolumeExtents.Add(new MsrVolumeExtent
                        {
                            StorageRefId = srcE.StorageRefId,
                            BayMask = srcE.BayMask,
                            ShareWeight = sliceW,
                            MovingToStorageRefId = dstPlan.StorageRefId,
                            MovingToBayMask = dstMask,
                            MoveDoneGb = 0f,
                            MoveTotalGb = MsrStorageArrayMath.ComputeMoveTotalGb(sliceLive),
                            IsBackgroundDrsMove = true,
                            Replica1StorageRefId = keepR1 ? srcE.Replica1StorageRefId : 0L,
                            Replica2StorageRefId = keepR2 ? srcE.Replica2StorageRefId : 0L,
                            Replica1BayMask = keepR1 ? srcE.Replica1BayMask : (byte)0xFF,
                            Replica2BayMask = keepR2 ? srcE.Replica2BayMask : (byte)0xFF,
                            ReplicaFlags = (keepR1 || keepR2) ? srcE.ReplicaFlags : (byte)0,
                            PrimaryDirtyGb = srcE.PrimaryDirtyGb,
                            Replica1DirtyGb = keepR1 ? srcE.Replica1DirtyGb : 0f,
                            Replica2DirtyGb = keepR2 ? srcE.Replica2DirtyGb : 0f,
                            OutageGraceSec = srcE.OutageGraceSec
                        });
                        if (dstArr != null)
                        {
                            MsrStorageVolumeScheduler.ReserveExtentCapacity(dstArr, dstMask, sliceAlloc, sliceLive, isMoving: true);
                            dstArr.DrsCooldownSec = MsrStorageDrsEngine.PostMoveCooldownSec;
                        }
                        MsrStorageArrayState srcArr = MsrHypervisorContext.GetStorageArrayState(srcE.StorageRefId);
                        if (srcArr != null)
                            srcArr.DrsCooldownSec = MsrStorageDrsEngine.PostMoveCooldownSec;
                        queued++;
                    }

                    remSrcW -= sliceW;
                    remDstW -= sliceW;
                    if (remSrcW <= 0.0001f)
                    {
                        si++;
                        if (si < _movingSrcExtentsScratch.Count)
                            remSrcW = _movingSrcExtentsScratch[si].ShareWeight;
                    }
                    if (remDstW <= 0.0001f)
                    {
                        di++;
                        if (di < _plannedDestExtentsScratch.Count)
                            remDstW = _plannedDestExtentsScratch[di].ShareWeight * movingWeight;
                    }
                }

                MsrStorageVolumeScheduler.NormalizeShareWeights(target.VolumeExtents);
            }
            else
            {
                for (int ei = 0; ei < _movingSrcExtentsScratch.Count; ei++)
                {
                    MsrVolumeExtent ext = _movingSrcExtentsScratch[ei];
                    queued += MsrStorageMigrationService.TryQueueContractExtentMoveOrSplit(
                        target, ext, MsrStorageVolumeScheduler.PoolArraysScratch, thinRatio,
                        preferWidePoolStripe: poolPolicy == MsrPlacementPolicy.Balanced && MsrStorageVolumeScheduler.PoolArraysScratch.Count > 1);
                }
            }

            MsrHypervisorContext.StateRevision++;
            MsrHypervisorContext.RequestImmediateNetworkSync();
            feedback = queued > 0
                ? $"Migrating '{target.Title}' ({queued} extent(s)) into ZFS Pool '{dispPool}'."
                : $"'{target.Title}' bound to ZFS Pool '{dispPool}'.";
            return true;
        }

        internal static bool TrySetRdStoragePool(long scopeId, string cleanGroup, string rawPoolName, out string feedback)
        {
            if (string.IsNullOrEmpty(cleanGroup))
            {
                feedback = "Invalid R&D Lab cluster.";
                return false;
            }

            string prefStored = MsrStorageArrayMath.NormalizePreferredPoolStored(rawPoolName);
            bool isAuto = string.IsNullOrEmpty(prefStored);
            if (!MsrHypervisorContext.SetGroupRdStoragePool(scopeId, cleanGroup, prefStored))
            {
                feedback = $"Could not update R&D Lab ZFS Pool on '{cleanGroup}'.";
                return false;
            }

            if (isAuto)
            {
                MsrHypervisorContext.StateRevision++;
                MsrHypervisorContext.RequestImmediateNetworkSync();
                feedback = $"R&D Lab '{cleanGroup}' set to Auto zpool selection (stripes across all active VDEVs).";
                return true;
            }

            string wantPoolKey = MsrStorageVolumeScheduler.NormalizePoolKey(prefStored);
            string dispPool = MsrStorageArrayMath.FormatPoolDisplayName(wantPoolKey);
            string scopedKey = MsrHypervisorContext.MakeScopedGroupKey(scopeId, cleanGroup);
            float rdUsedTb = MsrResearchEngine.GetGroupRdStorageUsedTb(scopeId, cleanGroup);

            if (string.IsNullOrEmpty(scopedKey) ||
                rdUsedTb <= 0.01f ||
                !MsrHypervisorContext.RdVolumeExtentsByGroup.TryGetValue(scopedKey, out List<MsrVolumeExtent> extents) ||
                extents == null || extents.Count == 0)
            {
                MsrHypervisorContext.StateRevision++;
                MsrHypervisorContext.RequestImmediateNetworkSync();
                feedback = $"R&D Lab '{cleanGroup}' dataset target set to '{dispPool}'.";
                return true;
            }

            MsrStorageVolumeScheduler.PoolArraysScratch.Clear();
            float sumTargetFreePhys = 0f;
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
                    if (!string.Equals(MsrServerGroups.SanitizeGroupName(srv.GroupName), cleanGroup, StringComparison.OrdinalIgnoreCase))
                        continue;
                    MsrStorageArrayService.EnsureArrayEvaluatedForCommand(srv);
                    MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(srv.ReferenceId);
                    if (arr != null && arr.Health != MsrArrayHealth.Offline && arr.Health != MsrArrayHealth.Empty && arr.UsableTb > 0.01f &&
                        string.Equals(MsrStorageVolumeScheduler.NormalizePoolKey(arr.PoolName), wantPoolKey, StringComparison.OrdinalIgnoreCase))
                    {
                        MsrStorageVolumeScheduler.PoolArraysScratch.Add(arr);
                        sumTargetFreePhys += Math.Max(0.1f, arr.UsableTb - (arr.LiveUsedTb + arr.PendingIncomingLiveTb));
                    }
                }
            }

            if (MsrStorageVolumeScheduler.PoolArraysScratch.Count == 0)
            {
                MsrHypervisorContext.StateRevision++;
                MsrHypervisorContext.RequestImmediateNetworkSync();
                feedback = $"R&D Lab '{cleanGroup}' pinned to '{dispPool}' (enroll online VDEVs in '{dispPool}' to migrate).";
                return true;
            }

            _keptPoolExtentsScratch.Clear();
            _movingSrcExtentsScratch.Clear();
            float movingWeight = 0f;
            for (int i = 0; i < extents.Count; i++)
            {
                MsrVolumeExtent ext = extents[i];
                if (ext.IsMoving)
                {
                    MsrStorageArrayState midDst = MsrHypervisorContext.GetStorageArrayState(ext.MovingToStorageRefId);
                    if (midDst != null && string.Equals(MsrStorageVolumeScheduler.NormalizePoolKey(midDst.PoolName), wantPoolKey, StringComparison.OrdinalIgnoreCase))
                    {
                        _keptPoolExtentsScratch.Add(ext);
                        continue;
                    }
                    ext.MovingToStorageRefId = 0L;
                    ext.MovingToBayMask = 0;
                    ext.MoveDoneGb = 0f;
                    ext.MoveTotalGb = 0f;
                    ext.LastMoveRateGBps = 0f;
                    ext.IsBackgroundDrsMove = false;
                }
                MsrStorageArrayState curArr = MsrHypervisorContext.GetStorageArrayState(ext.StorageRefId);
                if (curArr != null && string.Equals(MsrStorageVolumeScheduler.NormalizePoolKey(curArr.PoolName), wantPoolKey, StringComparison.OrdinalIgnoreCase))
                {
                    _keptPoolExtentsScratch.Add(ext);
                }
                else
                {
                    _movingSrcExtentsScratch.Add(ext);
                    movingWeight += ext.ShareWeight;
                }
            }

            if (_movingSrcExtentsScratch.Count == 0 || movingWeight <= 0.0001f)
            {
                MsrHypervisorContext.StateRevision++;
                MsrHypervisorContext.RequestImmediateNetworkSync();
                feedback = $"R&D Lab '{cleanGroup}' dataset bound to '{dispPool}'.";
                return true;
            }

            _plannedDestExtentsScratch.Clear();
            float weightDenom = Math.Max(0.1f, sumTargetFreePhys);
            for (int i = 0; i < MsrStorageVolumeScheduler.PoolArraysScratch.Count; i++)
            {
                MsrStorageArrayState a = MsrStorageVolumeScheduler.PoolArraysScratch[i];
                float freeP = Math.Max(0.1f, a.UsableTb - (a.LiveUsedTb + a.PendingIncomingLiveTb));
                _plannedDestExtentsScratch.Add(new MsrVolumeExtent
                {
                    StorageRefId = a.StorageRefId,
                    BayMask = 0xFF,
                    ShareWeight = freeP / weightDenom
                });
            }
            MsrStorageVolumeScheduler.NormalizeShareWeights(_plannedDestExtentsScratch);

            extents.Clear();
            for (int i = 0; i < _keptPoolExtentsScratch.Count; i++)
                extents.Add(_keptPoolExtentsScratch[i]);

            int si = 0;
            int di = 0;
            int queued = 0;
            float remSrcW = _movingSrcExtentsScratch[0].ShareWeight;
            float remDstW = _plannedDestExtentsScratch[0].ShareWeight * movingWeight;

            while (si < _movingSrcExtentsScratch.Count && di < _plannedDestExtentsScratch.Count)
            {
                float sliceW = Math.Min(remSrcW, remDstW);
                if (sliceW > 0.0001f)
                {
                    MsrVolumeExtent srcE = _movingSrcExtentsScratch[si];
                    MsrVolumeExtent dstPlan = _plannedDestExtentsScratch[di];
                    MsrStorageArrayState dstArr = MsrHypervisorContext.GetStorageArrayState(dstPlan.StorageRefId);
                    float sliceLive = Math.Max(0.05f, rdUsedTb * sliceW);
                    byte dstMask = dstArr != null && dstArr.Mode == MsrRaidMode.Jbod
                        ? MsrStorageTopologyMath.WidenJbodBayMaskForRd(dstArr, 0, Math.Max(0.5f, sliceLive), 0f)
                        : (byte)0xFF;

                    var rdSlice = new MsrVolumeExtent
                    {
                        StorageRefId = srcE.StorageRefId,
                        BayMask = srcE.BayMask,
                        ShareWeight = sliceW,
                        MovingToStorageRefId = dstPlan.StorageRefId,
                        MovingToBayMask = dstMask,
                        MoveDoneGb = 0f,
                        MoveTotalGb = MsrStorageArrayMath.ComputeMoveTotalGb(sliceLive),
                        IsBackgroundDrsMove = true
                    };
                    MsrStorageHaHealService.CopyNonCollidingHaReplicas(srcE, rdSlice, dstPlan.StorageRefId);
                    extents.Add(rdSlice);
                    if (dstArr != null)
                    {
                        MsrStorageVolumeScheduler.ReserveIncomingMoveCapacity(dstArr, dstMask, sliceLive, sliceLive, 0f);
                        dstArr.DrsCooldownSec = MsrStorageDrsEngine.PostMoveCooldownSec;
                    }
                    MsrHypervisorContext.RdEvacuatedStorageRefIds.Remove(dstPlan.StorageRefId);
                    queued++;
                }

                remSrcW -= sliceW;
                remDstW -= sliceW;
                if (remSrcW <= 0.0001f)
                {
                    si++;
                    if (si < _movingSrcExtentsScratch.Count)
                        remSrcW = _movingSrcExtentsScratch[si].ShareWeight;
                }
                if (remDstW <= 0.0001f)
                {
                    di++;
                    if (di < _plannedDestExtentsScratch.Count)
                        remDstW = _plannedDestExtentsScratch[di].ShareWeight * movingWeight;
                }
            }
            MsrStorageVolumeScheduler.NormalizeShareWeights(extents);

            MsrHypervisorContext.StateRevision++;
            MsrHypervisorContext.RequestImmediateNetworkSync();
            feedback = queued > 0
                ? $"Migrating R&D Lab '{cleanGroup}' scratch dataset ({queued} stripe(s)) -> '{dispPool}'."
                : $"R&D Lab '{cleanGroup}' dataset bound to '{dispPool}'.";
            return true;
        }
    }
}
