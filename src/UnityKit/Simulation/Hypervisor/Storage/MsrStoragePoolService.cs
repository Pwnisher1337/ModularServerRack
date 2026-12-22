using System;
using System.Collections.Generic;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// ZFS Pool lifecycle commands: create/delete pools, assign VDEVs, Drain &amp; Move workflows, and manual pool rebalance.
    /// </summary>
    internal static class MsrStoragePoolService
    {
        // =====================================================================
        // SAN POOL MANAGEMENT COMMANDS (Create / Policy / Assign / Delete / Rebalance)
        // =====================================================================
        internal static bool DoesServerHoldHostedData(long storageRefId, MsrStorageArrayState arr)
        {
            if (MsrHypervisorContext.HasStorageAllocatedVolumes(storageRefId))
                return true;
            if (arr != null && (arr.LiveUsedTb > 0.01f || arr.PendingIncomingLiveTb > 0.01f || arr.ReplicaReservedTb > 0.01f || arr.AllocatedTb > 0.01f || arr.HostedVolumeCount > 0 || arr.HasMovingVolume))
                return true;
            return false;
        }

        public static bool ExecuteStoragePoolAction(
            long scopeId,
            string groupName,
            MsrStoragePoolOp op,
            string poolName,
            MsrPlacementPolicy policy,
            IReadOnlyList<MsrStorageServer> targetServers,
            int contractId,
            out string feedback,
            MsrRaidMode vdevMode = MsrRaidMode.Raid5,
            string destPoolName = null,
            MsrStoragePoolRedundancyMode redundancyMode = MsrStoragePoolRedundancyMode.SingleHostOpenZfs,
            int snapshotRpoSeconds = 60,
            bool autoFailoverEnabled = false)
        {
            feedback = string.Empty;
            string cleanGroup = MsrServerGroups.SanitizeGroupName(groupName);
            string cleanPool = MsrStorageArrayMath.SanitizePoolName(poolName);
            string dispPool = MsrStorageArrayMath.FormatPoolDisplayName(cleanPool);

            switch (op)
            {
                case MsrStoragePoolOp.SetPoolTopology:
                {
                    bool ok = MsrStorageRebuildService.TrySetPoolVdevTopology(scopeId, cleanGroup, cleanPool, vdevMode, out feedback);
                    if (ok)
                        MsrStorageDrsEngine.NudgeSweep(2.5f);
                    return ok;
                }

                case MsrStoragePoolOp.UpsertPoolPolicy:
                {
                    if (string.IsNullOrEmpty(cleanGroup))
                    {
                        feedback = "Invalid cluster name.";
                        return false;
                    }
                    if (!MsrHypervisorContext.SetStoragePoolVdevMode(scopeId, cleanGroup, cleanPool, vdevMode))
                    {
                        feedback = $"Maximum of {MsrVeClusterConfig.MaxStoragePoolsPerCluster} ZFS pools reached in '{cleanGroup}'.";
                        return false;
                    }
                    if (redundancyMode != MsrStoragePoolRedundancyMode.SingleHostOpenZfs &&
                        MsrResearchEngine.IsUnlocked(MsrResearchNodeId.HaDistributedSanT3))
                    {
                        MsrHypervisorContext.SetStoragePoolRedundancyMode(scopeId, cleanGroup, cleanPool, redundancyMode);
                    }
                    int assigned = 0;
                    int blockedByData = 0;
                    if (targetServers != null)
                    {
                        for (int i = 0; i < targetServers.Count; i++)
                        {
                            MsrStorageServer srv = targetServers[i];
                            if (srv == null || srv.IsBeingDestroyed) continue;
                            if (!string.Equals(MsrServerGroups.SanitizeGroupName(srv.GroupName), cleanGroup, StringComparison.OrdinalIgnoreCase))
                                continue;
                            MsrStorageArrayService.EnsureArrayEvaluatedForCommand(srv);
                            MsrStorageArrayState arr = MsrHypervisorContext.GetOrCreateStorageArray(srv.ReferenceId);
                            if (arr != null && !string.Equals(MsrStorageVolumeScheduler.NormalizePoolKey(arr.PoolName), cleanPool, StringComparison.OrdinalIgnoreCase))
                            {
                                if (DoesServerHoldHostedData(srv.ReferenceId, arr))
                                {
                                    blockedByData++;
                                    continue;
                                }
                                arr.PoolName = cleanPool;
                                assigned++;
                            }
                            if (arr != null && arr.Health == MsrArrayHealth.Offline)
                                MsrStorageCommandService.TryReinitializeFaultedVdev(srv, out _);
                        }
                    }
                    MsrStorageDrsEngine.NudgeSweep(2.5f);
                    MsrHypervisorContext.StateRevision++;
                    MsrHypervisorContext.RequestImmediateNetworkSync();
                    string topoLbl = MsrStorageArrayMath.FormatRaidModeShort(vdevMode);
                    feedback = assigned > 0
                        ? (blockedByData > 0
                            ? $"ZFS Pool '{dispPool}' ({topoLbl}) created with {assigned} empty VDEV(s) ({blockedByData} skipped — hold data, Drain/Evacuate to current zpool first)."
                            : $"ZFS Pool '{dispPool}' ({topoLbl}) created with {assigned} VDEV Shelf(s).")
                        : (blockedByData > 0
                            ? $"ZFS Pool '{dispPool}' ({topoLbl}) created empty ({blockedByData} selected VDEV(s) hold data — Drain/Evacuate to current zpool before moving)."
                            : $"ZFS Pool '{dispPool}' ({topoLbl}) ready.");
                    return true;
                }

                case MsrStoragePoolOp.AssignServersToPool:
                {
                    if (string.IsNullOrEmpty(cleanGroup) || targetServers == null || targetServers.Count == 0)
                    {
                        feedback = "Select at least one 2U VDEV Shelf to assign to a ZFS Pool.";
                        return false;
                    }
                    if (!string.IsNullOrEmpty(cleanPool))
                    {
                        MsrVeClusterConfig cfg = MsrHypervisorContext.GetOrCreateClusterConfig(scopeId, cleanGroup);
                        if (cfg != null && cfg.FindStoragePool(cleanPool) == null)
                        {
                            if (cfg.UpsertStoragePool(cleanPool, MsrPlacementPolicy.Balanced, cfg.DefaultPoolVdevMode) == null)
                            {
                                feedback = $"Maximum of {MsrVeClusterConfig.MaxStoragePoolsPerCluster} ZFS pools reached in '{cleanGroup}'.";
                                return false;
                            }
                        }
                    }
                    int moved = 0;
                    int recovered = 0;
                    int blockedByData = 0;
                    string lastBlockedName = null;
                    string lastBlockedPool = null;
                    for (int i = 0; i < targetServers.Count; i++)
                    {
                        MsrStorageServer srv = targetServers[i];
                        if (srv == null || srv.IsBeingDestroyed) continue;
                        if (!string.Equals(MsrServerGroups.SanitizeGroupName(srv.GroupName), cleanGroup, StringComparison.OrdinalIgnoreCase))
                            continue;
                        MsrStorageArrayService.EnsureArrayEvaluatedForCommand(srv);
                        MsrStorageArrayState arr = MsrHypervisorContext.GetOrCreateStorageArray(srv.ReferenceId);
                        if (arr != null && !string.Equals(MsrStorageVolumeScheduler.NormalizePoolKey(arr.PoolName), cleanPool, StringComparison.OrdinalIgnoreCase))
                        {
                            if (DoesServerHoldHostedData(srv.ReferenceId, arr))
                            {
                                blockedByData++;
                                lastBlockedName = srv.DisplayName;
                                lastBlockedPool = MsrStorageArrayMath.FormatPoolDisplayName(arr.PoolName);
                                continue;
                            }
                            arr.PoolName = cleanPool;
                            moved++;
                        }
                        if (arr != null && arr.Health == MsrArrayHealth.Offline &&
                            MsrStorageCommandService.TryReinitializeFaultedVdev(srv, out _))
                        {
                            recovered++;
                        }
                    }
                    if (moved == 0 && recovered == 0 && blockedByData > 0)
                    {
                        feedback = blockedByData == 1 && !string.IsNullOrEmpty(lastBlockedName)
                            ? $"Cannot move '{lastBlockedName}' to '{dispPool}': VDEV holds data in '{lastBlockedPool}' — Drain / Evacuate it to '{lastBlockedPool}' first."
                            : $"Cannot move {blockedByData} VDEV(s) to '{dispPool}': they hold data — Drain / Evacuate them to their current zpool first.";
                        return false;
                    }
                    MsrStorageDrsEngine.NudgeSweep(2.5f);
                    MsrHypervisorContext.StateRevision++;
                    MsrHypervisorContext.RequestImmediateNetworkSync();
                    string skipPart = blockedByData > 0 ? $" ({blockedByData} skipped — hold data, Drain/Evacuate first)" : string.Empty;
                    feedback = moved > 0
                        ? $"Moved {moved} empty VDEV Shelf(s) to '{dispPool}'" + (recovered > 0 ? $" ({recovered} faulted VDEV reinitialized)" : string.Empty) + skipPart + "."
                        : recovered > 0
                            ? $"Reinitialized {recovered} faulted VDEV(s) in '{dispPool}'{skipPart}."
                            : $"Target server(s) are already in '{dispPool}'.";
                    return moved > 0 || recovered > 0;
                }

                case MsrStoragePoolOp.DeletePool:
                {
                    if (string.IsNullOrEmpty(cleanPool))
                    {
                        feedback = "Default zpool is permanent and cannot be deleted.";
                        return false;
                    }
                    if (MsrHypervisorContext.IsPoolReplicaTarget(scopeId, cleanGroup, cleanPool))
                    {
                        feedback = $"Cannot dissolve '{cleanPool}': it is an active ZFS Backup Target. Remove incoming replication links first.";
                        return false;
                    }
                    // OpenZFS rule: cannot dissolve a zpool while member VDEVs still host live ZVOL data!
                    foreach (MsrRack12U rack in MsrRack12U.ActiveRacks)
                    {
                        if (rack == null || rack.IsBeingDestroyed || rack.IsCursor || rack.RailBoard?.Structures == null) continue;
                        if (scopeId > 0L && MsrHypervisorContext.GetNetworkScopeId(rack.DataCableNetwork, rack) != scopeId) continue;
                        var structs = rack.RailBoard.Structures;
                        for (int si = 0; si < structs.Count; si++)
                        {
                            if (!(structs[si] is MsrStorageServer srv) || srv.IsBeingDestroyed) continue;
                            if (!string.Equals(MsrServerGroups.SanitizeGroupName(srv.GroupName), cleanGroup, StringComparison.OrdinalIgnoreCase)) continue;
                            MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(srv.ReferenceId);
                            if (arr != null &&
                                string.Equals(MsrStorageVolumeScheduler.NormalizePoolKey(arr.PoolName), cleanPool, StringComparison.OrdinalIgnoreCase) &&
                                DoesServerHoldHostedData(srv.ReferenceId, arr))
                            {
                                feedback = $"Cannot dissolve '{cleanPool}': zpool still hosts ZVOL data — Drain '{cleanPool}' to another zpool first.";
                                return false;
                            }
                        }
                    }
                    bool ok = MsrHypervisorContext.DeleteStoragePool(scopeId, cleanGroup, cleanPool);
                    if (ok)
                    {
                        MsrStorageDrsEngine.NudgeSweep(2.5f);
                        MsrHypervisorContext.RequestImmediateNetworkSync();
                        feedback = $"Dissolved ZFS Pool '{cleanPool}' — empty VDEV shelves returned to Default zpool.";
                    }
                    else
                    {
                        feedback = $"ZFS Pool '{cleanPool}' was not found.";
                    }
                    return ok;
                }

                case MsrStoragePoolOp.RebalancePoolNow:
                {
                    return TryRebalancePoolNow(scopeId, cleanGroup, cleanPool, out feedback);
                }

                case MsrStoragePoolOp.SetContractPool:
                {
                    return MsrStoragePoolMigrationService.TrySetContractStoragePool(scopeId, contractId, poolName, out feedback);
                }

                case MsrStoragePoolOp.SetRdPool:
                {
                    return MsrStoragePoolMigrationService.TrySetRdStoragePool(scopeId, cleanGroup, poolName, out feedback);
                }

                case MsrStoragePoolOp.ReinitializeVdev:
                {
                    if (targetServers == null || targetServers.Count == 0)
                    {
                        feedback = "No target VDEV Shelf selected.";
                        return false;
                    }
                    int okCnt = 0;
                    string lastMsg = string.Empty;
                    for (int i = 0; i < targetServers.Count; i++)
                    {
                        if (MsrStorageCommandService.TryReinitializeFaultedVdev(targetServers[i], out string msg))
                            okCnt++;
                        if (!string.IsNullOrEmpty(msg))
                            lastMsg = msg;
                    }
                    if (okCnt > 0)
                        MsrStorageDrsEngine.NudgeSweep(2.5f);
                    feedback = okCnt > 1
                        ? $"Reinitialized {okCnt} faulted VDEV shelf(s)."
                        : (!string.IsNullOrEmpty(lastMsg) ? lastMsg : "No faulted VDEV could be reinitialized.");
                    return okCnt > 0;
                }

                case MsrStoragePoolOp.DrainPoolToPool:
                {
                    bool ok = MsrStoragePoolMigrationService.TryDrainStoragePoolToPool(scopeId, cleanGroup, poolName, destPoolName, out feedback);
                    if (ok)
                        MsrStorageDrsEngine.NudgeSweep(3.5f);
                    return ok;
                }

                case MsrStoragePoolOp.ConfigureReplication:
                {
                    return MsrStorageReplicationService.TryConfigureReplication(
                        scopeId, cleanGroup, poolName, destPoolName, snapshotRpoSeconds, autoFailoverEnabled, out feedback);
                }

                case MsrStoragePoolOp.FailoverToReplica:
                {
                    return MsrStorageReplicationService.TryFailoverToReplica(
                        scopeId, cleanGroup, poolName, out feedback);
                }

                case MsrStoragePoolOp.RestoreFromReplica:
                {
                    return MsrStorageReplicationService.TryRestorePrimaryFromReplica(
                        scopeId, cleanGroup, poolName, out feedback);
                }

                case MsrStoragePoolOp.SetPoolRedundancyMode:
                {
                    return MsrStorageHaHealService.TrySetPoolRedundancyMode(
                        scopeId, cleanGroup, poolName, redundancyMode, out feedback);
                }

                case MsrStoragePoolOp.DrainAndMoveServersToPool:
                {
                    if (string.IsNullOrEmpty(cleanGroup) || targetServers == null || targetServers.Count == 0)
                    {
                        feedback = "Select at least one shelf to move.";
                        return false;
                    }
                    if (!string.IsNullOrEmpty(cleanPool))
                    {
                        MsrVeClusterConfig cfg = MsrHypervisorContext.GetOrCreateClusterConfig(scopeId, cleanGroup);
                        if (cfg != null && cfg.FindStoragePool(cleanPool) == null)
                        {
                            if (cfg.UpsertStoragePool(cleanPool, MsrPlacementPolicy.Balanced, cfg.DefaultPoolVdevMode) == null)
                            {
                                feedback = $"Maximum of {MsrVeClusterConfig.MaxStoragePoolsPerCluster} ZFS pools reached in '{cleanGroup}'.";
                                return false;
                            }
                        }
                    }

                    int movedNow = 0;
                    int drainingToMove = 0;
                    int blocked = 0;
                    string lastReason = string.Empty;

                    // Two-pass Drain & Move:
                    // Pass 1: Move already-empty shelves immediately and pre-fence ALL populated targets (and cancel incoming moves to them)
                    //         so batch Drain & Move NEVER cross-evacuates data from target #1 onto targets #2..N!
                    var preFenced = new List<PreFencedDrainEntry>(targetServers.Count);
                    for (int i = 0; i < targetServers.Count; i++)
                    {
                        MsrStorageServer srv = targetServers[i];
                        if (srv == null || srv.IsBeingDestroyed) continue;
                        if (!string.Equals(MsrServerGroups.SanitizeGroupName(srv.GroupName), cleanGroup, StringComparison.OrdinalIgnoreCase))
                            continue;

                        MsrStorageArrayService.EnsureArrayEvaluatedForCommand(srv);
                        MsrStorageArrayState arr = MsrHypervisorContext.GetOrCreateStorageArray(srv.ReferenceId);
                        if (arr == null) continue;

                        string srcPoolKey = MsrStorageVolumeScheduler.NormalizePoolKey(arr.PoolName);
                        if (string.Equals(srcPoolKey, cleanPool, StringComparison.OrdinalIgnoreCase))
                        {
                            if (arr.HasPendingPoolMove)
                            {
                                arr.HasPendingPoolMove = false;
                                arr.PendingPoolMoveTarget = string.Empty;
                            }
                            continue;
                        }

                        if (!DoesServerHoldHostedData(srv.ReferenceId, arr))
                        {
                            arr.PoolName = cleanPool;
                            arr.HasPendingPoolMove = false;
                            arr.PendingPoolMoveTarget = string.Empty;
                            if (arr.Health == MsrArrayHealth.Offline)
                                MsrStorageCommandService.TryReinitializeFaultedVdev(srv, out _);
                            movedNow++;
                            continue;
                        }

                        bool hadPrevMaint = MsrHypervisorContext.MaintenanceHosts.TryGetValue(srv.ReferenceId, out MsrHostMaintenanceRecord prevMaintRec);
                        bool hadPrevRdEvac = MsrHypervisorContext.RdEvacuatedStorageRefIds.Contains(srv.ReferenceId);
                        if (!hadPrevMaint || prevMaintRec == null || prevMaintRec.State != MsrHostMaintenanceState.Draining)
                        {
                            MsrHypervisorContext.MaintenanceHosts[srv.ReferenceId] = new MsrHostMaintenanceRecord
                            {
                                HostRefId = srv.ReferenceId,
                                State = MsrHostMaintenanceState.Draining,
                                DrainElapsedSec = 0f,
                                DrainDurationSec = 1.0f
                            };
                        }
                        MsrHypervisorContext.RdEvacuatedStorageRefIds.Add(srv.ReferenceId);
                        MsrStorageMigrationService.CancelIncomingMovesToServer(srv.ReferenceId);
                        preFenced.Add(new PreFencedDrainEntry
                        {
                            Server = srv,
                            HadPrevMaint = hadPrevMaint,
                            PrevMaintRec = prevMaintRec,
                            HadPrevRdEvac = hadPrevRdEvac
                        });
                    }

                    // Pass 2: Launch evacuations strictly onto non-fenced sibling VDEVs (with per-server rollback if blocked)
                    for (int i = 0; i < preFenced.Count; i++)
                    {
                        PreFencedDrainEntry entry = preFenced[i];
                        int outcome = TryLaunchPreFencedDrainAndMove(scopeId, cleanGroup, entry, cleanPool, out string rsn);
                        if (outcome == 1) movedNow++;
                        else if (outcome == 2) drainingToMove++;
                        else if (outcome < 0)
                        {
                            blocked++;
                            if (!string.IsNullOrEmpty(rsn))
                                lastReason = rsn;
                        }
                    }

                    if (movedNow == 0 && drainingToMove == 0)
                    {
                        feedback = !string.IsNullOrEmpty(lastReason)
                            ? lastReason
                            : $"Target server(s) are already in '{dispPool}'.";
                        return false;
                    }

                    MsrStorageDrsEngine.NudgeSweep(2.5f);
                    MsrHypervisorContext.StateRevision++;
                    MsrHypervisorContext.RequestImmediateNetworkSync();

                    string skipPart = blocked > 0 ? $" ({blocked} skipped — no sibling room)" : string.Empty;
                    if (drainingToMove > 0 && movedNow > 0)
                        feedback = $"Moved {movedNow} empty VDEV(s) & draining {drainingToMove} VDEV(s) into '{dispPool}' once empty{skipPart}.";
                    else if (drainingToMove > 0)
                        feedback = $"Draining {drainingToMove} VDEV(s) in their current zpool -> auto-moving to '{dispPool}' once empty{skipPart}.";
                    else
                        feedback = $"Moved {movedNow} empty VDEV Shelf(s) to '{dispPool}'{skipPart}.";
                    return true;
                }
            }

            return false;
        }

        private struct PreFencedDrainEntry
        {
            public MsrStorageServer Server;
            public bool HadPrevMaint;
            public MsrHostMaintenanceRecord PrevMaintRec;
            public bool HadPrevRdEvac;
        }

        private static void RollbackPreFencedDrainEntry(PreFencedDrainEntry entry)
        {
            if (entry.Server == null) return;
            if (entry.HadPrevMaint && entry.PrevMaintRec != null)
                MsrHypervisorContext.MaintenanceHosts[entry.Server.ReferenceId] = entry.PrevMaintRec;
            else
                MsrHypervisorContext.MaintenanceHosts.Remove(entry.Server.ReferenceId);
            if (!entry.HadPrevRdEvac)
                MsrHypervisorContext.RdEvacuatedStorageRefIds.Remove(entry.Server.ReferenceId);
        }

        // Returns: 0 = already in destPool (no-op), 1 = moved immediately (empty), 2 = draining to auto-move, -1 = blocked
        private static int TryLaunchPreFencedDrainAndMove(
            long scopeId,
            string cleanGroup,
            PreFencedDrainEntry entry,
            string destPoolKey,
            out string reason)
        {
            reason = string.Empty;
            MsrStorageServer srv = entry.Server;
            if (srv == null || srv.IsBeingDestroyed) return -1;

            MsrStorageArrayState arr = MsrHypervisorContext.GetOrCreateStorageArray(srv.ReferenceId);
            if (arr == null)
            {
                RollbackPreFencedDrainEntry(entry);
                return -1;
            }

            string srcPoolKey = MsrStorageVolumeScheduler.NormalizePoolKey(arr.PoolName);
            string srcPoolDisp = MsrStorageArrayMath.FormatPoolDisplayName(srcPoolKey);
            if (string.Equals(srcPoolKey, destPoolKey, StringComparison.OrdinalIgnoreCase))
            {
                RollbackPreFencedDrainEntry(entry);
                if (arr.HasPendingPoolMove)
                {
                    arr.HasPendingPoolMove = false;
                    arr.PendingPoolMoveTarget = string.Empty;
                }
                return 0;
            }

            // If all remaining extents on this shelf are already moving cleanly to unfenced siblings, just attach PendingPoolMove!
            MsrStorageMigrationService.GetServerOutgoingMoveProgress(srv.ReferenceId, out int curMoving, out float curProg01);
            bool hasStationaryMovable = MsrStorageMigrationService.HasMovableHostedExtents(srv.ReferenceId);
            if (curMoving > 0 && !hasStationaryMovable)
            {
                arr.HasPendingPoolMove = true;
                arr.PendingPoolMoveTarget = destPoolKey;
                if (MsrHypervisorContext.MaintenanceHosts.TryGetValue(srv.ReferenceId, out MsrHostMaintenanceRecord existingRec) && existingRec != null)
                {
                    existingRec.State = MsrHostMaintenanceState.Draining;
                    existingRec.DrainElapsedSec = Mathf.Clamp01(curProg01);
                    existingRec.DrainDurationSec = 1.0f;
                }
                return 2;
            }

            // Verify healthy unfenced sibling VDEVs in srcPoolKey have enough physical free headroom to absorb stationary blocks
            ComputeSamePoolSiblingFreeHeadroom(scopeId, cleanGroup, srv.ReferenceId, srcPoolKey, out int sibCount, out float sibFreePhysTb);
            if (sibCount == 0 && curMoving == 0)
            {
                RollbackPreFencedDrainEntry(entry);
                reason = $"Cannot empty '{srv.DisplayName}': no other working shelf in '{srcPoolDisp}' to take its data — use 'Move data...' on '{srcPoolDisp}' instead.";
                return -1;
            }
            if (curMoving == 0 && arr.LiveUsedTb > 0.05f && sibFreePhysTb < arr.LiveUsedTb - 0.05f)
            {
                RollbackPreFencedDrainEntry(entry);
                reason = $"Cannot empty '{srv.DisplayName}': the other shelves in '{srcPoolDisp}' only have {MsrHardwareSpecs.FormatStorageTb(sibFreePhysTb)} free (need {MsrHardwareSpecs.FormatStorageTb(arr.LiveUsedTb)}).";
                return -1;
            }

            bool started = MsrStorageMigrationService.TryStartMoveVolume(srv.ReferenceId, -1, 0L, -1, out string mvReason);
            MsrStorageMigrationService.GetServerOutgoingMoveProgress(srv.ReferenceId, out int movingCnt, out float prog01);
            if (movingCnt > 0)
            {
                arr.HasPendingPoolMove = true;
                arr.PendingPoolMoveTarget = destPoolKey;
                if (MsrHypervisorContext.MaintenanceHosts.TryGetValue(srv.ReferenceId, out MsrHostMaintenanceRecord drainRec) && drainRec != null)
                {
                    drainRec.State = MsrHostMaintenanceState.Draining;
                    drainRec.DrainElapsedSec = Mathf.Clamp01(prog01);
                    drainRec.DrainDurationSec = 1.0f;
                }
                return 2;
            }

            if (!DoesServerHoldHostedData(srv.ReferenceId, arr))
            {
                arr.PoolName = destPoolKey;
                arr.HasPendingPoolMove = false;
                arr.PendingPoolMoveTarget = string.Empty;
                MsrHypervisorContext.MaintenanceHosts.Remove(srv.ReferenceId);
                MsrHypervisorContext.RdEvacuatedStorageRefIds.Remove(srv.ReferenceId);
                return 1;
            }

            // Roll back fencing if no evacuation moves could be queued (e.g., all remaining extents are NeedsResync or unmovable)
            RollbackPreFencedDrainEntry(entry);
            reason = !string.IsNullOrEmpty(mvReason)
                ? mvReason
                : $"Could not evacuate '{srv.DisplayName}' within '{srcPoolDisp}' ({(started ? "no movable blocks" : "blocked")}).";
            return -1;
        }

        private static void ComputeSamePoolSiblingFreeHeadroom(
            long scopeId,
            string cleanGroup,
            long excludeRefId,
            string poolKey,
            out int siblingCount,
            out float freePhysTb)
        {
            siblingCount = 0;
            freePhysTb = 0f;
            foreach (MsrRack12U rack in MsrRack12U.ActiveRacks)
            {
                if (rack == null || rack.IsBeingDestroyed || rack.IsCursor || !rack.IsEffectivelyOnline) continue;
                long rScope = MsrHypervisorContext.GetNetworkScopeId(rack.DataCableNetwork, rack);
                if (scopeId > 0L && rScope != scopeId) continue;
                var structs = rack.RailBoard?.Structures;
                if (structs == null) continue;
                for (int i = 0; i < structs.Count; i++)
                {
                    if (!(structs[i] is MsrStorageServer candSrv) || candSrv.IsBeingDestroyed || candSrv.ReferenceId == excludeRefId) continue;
                    if (MsrStorageVolumeScheduler.IsStorageFencedForMaintenance(candSrv.ReferenceId)) continue;
                    if (!string.Equals(MsrServerGroups.SanitizeGroupName(candSrv.GroupName), cleanGroup, StringComparison.OrdinalIgnoreCase)) continue;
                    MsrStorageArrayService.EnsureArrayEvaluatedForCommand(candSrv);
                    MsrStorageArrayState candArr = MsrHypervisorContext.GetStorageArrayState(candSrv.ReferenceId);
                    if (candArr == null || candArr.Health == MsrArrayHealth.Offline || candArr.IsVdevFormatInit || candArr.UsableTb <= 0.01f) continue;
                    if (!string.Equals(MsrStorageVolumeScheduler.NormalizePoolKey(candArr.PoolName), poolKey, StringComparison.OrdinalIgnoreCase)) continue;

                    siblingCount++;
                    if (!candArr.IsSanFull)
                        freePhysTb += Math.Max(0f, candArr.UsableTb * 0.96f - (candArr.LiveUsedTb + candArr.PendingIncomingLiveTb));
                }
            }
        }

        private static bool TryRebalancePoolNow(long scopeId, string cleanGroup, string cleanPool, out string feedback)
        {
            string dispPool = MsrStorageArrayMath.FormatPoolDisplayName(cleanPool);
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
                    if (!string.Equals(MsrServerGroups.SanitizeGroupName(srv.GroupName), cleanGroup, StringComparison.OrdinalIgnoreCase))
                        continue;
                    MsrStorageArrayService.EnsureArrayEvaluatedForCommand(srv);
                    MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(srv.ReferenceId);
                    if (arr == null || arr.Health == MsrArrayHealth.Offline || arr.Health == MsrArrayHealth.Empty || arr.UsableTb <= 0.01f)
                        continue;
                    if (string.Equals(MsrStorageVolumeScheduler.NormalizePoolKey(arr.PoolName), cleanPool, StringComparison.OrdinalIgnoreCase))
                        MsrStorageVolumeScheduler.PoolArraysScratch.Add(arr);
                }
            }

            if (MsrStorageVolumeScheduler.PoolArraysScratch.Count < 2)
            {
                feedback = $"'{dispPool}' needs at least 2 online Storage Servers to rebalance.";
                return false;
            }

            float effThin = MsrHypervisorContext.NormalizeSanThinRatio(MsrHypervisorContext.GetGroupSanThinRatio(scopeId, cleanGroup));
            MsrPlacementPolicy pol = MsrHypervisorContext.GetStoragePoolPolicy(scopeId, cleanGroup, cleanPool);
            var contracts = MsrHypervisorContext.ActiveContracts;

            int actions = 0;
            for (int step = 0; step < 8; step++)
            {
                if (MsrStorageDrsEngine.TryWidenBalancedPoolContracts(cleanGroup, cleanPool, MsrStorageVolumeScheduler.PoolArraysScratch, contracts, effThin) ||
                    MsrStorageDrsEngine.TryEqualizeZpoolStripeWeights(cleanGroup, cleanPool, MsrStorageVolumeScheduler.PoolArraysScratch, contracts, effThin))
                    actions++;
                else
                    break;
            }

            float poolUsable = 0f, poolLive = 0f, poolEffIo = 0f, poolFgIo = 0f;
            for (int i = 0; i < MsrStorageVolumeScheduler.PoolArraysScratch.Count; i++)
            {
                poolUsable += MsrStorageVolumeScheduler.PoolArraysScratch[i].UsableTb;
                poolLive += MsrStorageVolumeScheduler.PoolArraysScratch[i].LiveUsedTb;
                poolEffIo += MsrStorageVolumeScheduler.PoolArraysScratch[i].EffectiveIoGbps;
                poolFgIo += MsrStoragePlacementMath.GetObservedArrayLiveIoGbps(MsrStorageVolumeScheduler.PoolArraysScratch[i]);
            }
            float avgPhys = poolUsable > 0.01f ? (poolLive / poolUsable) : 0f;
            float avgIo = poolEffIo > 0.01f ? (poolFgIo / poolEffIo) : 0f;

            for (int i = 0; i < MsrStorageVolumeScheduler.PoolArraysScratch.Count; i++)
            {
                MsrStorageArrayState arr = MsrStorageVolumeScheduler.PoolArraysScratch[i];
                float fgIo = MsrStoragePlacementMath.GetObservedArrayLiveIoGbps(arr);
                float ioUtil = arr.EffectiveIoGbps > 0.01f ? (fgIo / arr.EffectiveIoGbps) : 0f;
                float physUtil = arr.UsableTb > 0.01f ? (arr.LiveUsedTb / arr.UsableTb) : 0f;
                if (!arr.HasMovingVolume && ((ioUtil > 0.70f && ioUtil > avgIo + 0.12f) || (physUtil > 0.84f && physUtil > avgPhys + 0.07f)))
                {
                    if (MsrStorageDrsEngine.TrySpreadHotArrayLoad(null, cleanGroup, arr, MsrStorageVolumeScheduler.PoolArraysScratch, contracts, effThin))
                        actions++;
                }
            }

            if (actions > 0)
            {
                MsrHypervisorContext.StateRevision++;
                MsrHypervisorContext.RequestImmediateNetworkSync();
                feedback = $"Scrub & Rebalance started on '{dispPool}': striping {actions} ZVOL extent(s) evenly across {MsrStorageVolumeScheduler.PoolArraysScratch.Count} VDEV shelves.";
                return true;
            }

            feedback = $"'{dispPool}' ZVOLs are already balanced across all {MsrStorageVolumeScheduler.PoolArraysScratch.Count} active VDEV shelves.";
            return false;
        }
    }
}
