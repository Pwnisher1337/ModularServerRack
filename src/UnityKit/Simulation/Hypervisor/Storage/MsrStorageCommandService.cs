using System;
using System.Collections.Generic;
using Assets.Scripts;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Player-initiated VDEV/array commands: faulted VDEV reinitialization, RAID/ZFS mode changes, hot spares, WAN resync, and batch actions.
    /// </summary>
    internal static class MsrStorageCommandService
    {
        /// <summary>
        /// Explicitly reinitializes a faulted (<see cref="MsrArrayHealth.Offline"/>) or empty VDEV shelf using
        /// all currently seated healthy SSDs (inheriting its zpool's target topology). Requires 0 seated failed SSDs
        /// and at least 1 healthy SSD. Any non-Maintenance ZVOLs previously hosted on the faulted VDEV remain
        /// flagged <c>NeedsResync</c> so WAN recovery is never bypassed.
        /// </summary>
        public static bool TryReinitializeFaultedVdev(MsrStorageServer srv, out string feedback)
        {
            if (srv == null || srv.IsBeingDestroyed)
            {
                feedback = "Storage Server not found.";
                return false;
            }

            MsrStorageArrayState arr = MsrHypervisorContext.GetOrCreateStorageArray(srv.ReferenceId);
            MsrStorageArrayService.ReadServerSlots(srv, arr, forceUnityRead: true);
            MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(arr, MsrStorageArrayService.BayTierScratch, MsrStorageArrayService.BayOccScratch, MsrStorageArrayService.BayHealthyScratch);

            if (arr.Health != MsrArrayHealth.Offline && arr.Health != MsrArrayHealth.Empty)
            {
                feedback = $"'{srv.DisplayName}' is already {MsrStorageArrayMath.FormatArrayHealthShort(arr.Health)}.";
                return false;
            }

            int healthy = 0;
            int failed = 0;
            for (int b = 0; b < 8; b++)
            {
                if (!MsrStorageArrayService.BayOccScratch[b]) continue;
                if (MsrStorageArrayService.BayHealthyScratch[b]) healthy++;
                else failed++;
            }

            if (failed > 0)
            {
                feedback = $"Pull {failed} failed (0% SMART) SSD{(failed == 1 ? "" : "s")} from '{srv.DisplayName}' first.";
                return false;
            }
            if (healthy == 0)
            {
                feedback = $"Insert at least 1 healthy SSD into '{srv.DisplayName}' before reinitializing.";
                return false;
            }

            long scopeId = 0L;
            if (srv.TryGetMountedRack(out MsrRack12U rack) && rack != null)
                scopeId = MsrHypervisorContext.GetNetworkScopeId(rack.DataCableNetwork, rack);
            string cleanGrp = MsrServerGroups.SanitizeGroupName(srv.GroupName);
            MsrRaidMode desiredTopo = !string.IsNullOrEmpty(cleanGrp)
                ? MsrHypervisorContext.GetStoragePoolVdevMode(scopeId, cleanGrp, arr.PoolName)
                : arr.Mode;
            MsrRaidMode targetMode = MsrStorageTopologyMath.ResolveBestAchievableVdevMode(desiredTopo, healthy);

            arr.EvictedFailedBayMask = 0;
            arr.ProactivePullBayMask = 0;
            arr.SpareBayIndex = -1;
            if (!MsrStorageRebuildService.TryAutoSyncVdevToPoolMode(srv, arr, scopeId, targetMode))
            {
                feedback = $"Cannot reinitialize '{srv.DisplayName}' with {healthy} healthy SSD(s) right now (verify quiesced capacity headroom).";
                return false;
            }

            MsrStorageArrayService.PushMirrorIfChanged(srv, arr, srv.IsHostedRackOnline());
            MsrHypervisorContext.TickAccumulator = MsrHypervisorContext.TickIntervalSeconds;
            MsrHypervisorContext.StateRevision++;
            MsrHypervisorContext.RequestImmediateNetworkSync();
            feedback = $"Reinitialized '{srv.DisplayName}' as {MsrStorageArrayMath.FormatRaidGeometryShort(arr.Mode, arr.MemberCount)} ({MsrHardwareSpecs.FormatStorageTb(arr.UsableTb)} usable).";
            return true;
        }

        public static bool TrySetArrayMode(MsrStorageServer srv, MsrRaidMode newMode, out string feedback)
        {
            if (srv == null || srv.IsBeingDestroyed)
            {
                feedback = "Storage Server not found.";
                return false;
            }

            MsrStorageArrayState arr = MsrHypervisorContext.GetOrCreateStorageArray(srv.ReferenceId);
            MsrStorageArrayService.ReadServerSlots(srv, arr, forceUnityRead: true);
            MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(arr, MsrStorageArrayService.BayTierScratch, MsrStorageArrayService.BayOccScratch, MsrStorageArrayService.BayHealthyScratch);

            bool wasOffline = arr.Health == MsrArrayHealth.Offline;
            if (arr.Mode == newMode && !wasOffline)
            {
                feedback = $"'{srv.DisplayName}' is already configured as {MsrStorageArrayMath.FormatRaidModeShort(newMode)}.";
                return true;
            }

            bool inMaint = MsrHypervisorContext.GetHostMaintenanceState(srv.ReferenceId) == MsrHostMaintenanceState.InMaintenance;
            if (wasOffline && !inMaint)
                MsrStorageArrayService.HandleServerDataLoss(srv.ReferenceId, srv.HostDisplayName, MsrStorageDataLossCause.VdevFaultInPlace, 0xFF);

            long scopeId = 0L;
            if (srv.TryGetMountedRack(out MsrRack12U rack) && rack != null)
                scopeId = MsrHypervisorContext.GetNetworkScopeId(rack.DataCableNetwork, rack);
            float thinRatio = MsrHypervisorContext.GetGroupSanThinRatio(scopeId, srv.GroupName);
            bool ignoreStale = wasOffline && !inMaint;

            bool hasHostedVolumes = !ignoreStale &&
                                    (arr.AllocatedTb > 0.01f || arr.LiveUsedTb > 0.01f || arr.HostedVolumeCount > 0 ||
                                     MsrHypervisorContext.HasStorageAllocatedVolumes(srv.ReferenceId));
            if (hasHostedVolumes && arr.Mode != newMode)
            {
                feedback = $"Cannot reformat '{srv.DisplayName}' to {MsrStorageArrayMath.FormatRaidModeShort(newMode)} while hosting ZVOL data — drain or evacuate first.";
                return false;
            }

            if (!MsrStorageTopologyMath.TryPreviewSetArrayMode(
                    arr.Mode, newMode, arr.SpareBayIndex,
                    ignoreStale ? 0f : (arr.LiveUsedTb + arr.PendingIncomingLiveTb),
                    ignoreStale ? 0f : arr.AllocatedTb,
                    ignoreStale ? 0 : arr.HostedVolumeCount,
                    thinRatio,
                    MsrStorageArrayService.BayTierScratch, MsrStorageArrayService.BayOccScratch, MsrStorageArrayService.BayHealthyScratch,
                    out MsrStorageUnitArrayMirror previewMirror,
                    out _,
                    out feedback))
            {
                return false;
            }

            // Apply layout commit
            arr.Mode = newMode;
            arr.SpareBayIndex = previewMirror.SpareBayIndex;
            arr.EvictedFailedBayMask = 0;
            arr.ProactivePullBayMask = 0;
            arr.SpareDelaySec = 0f;
            arr.MemberCount = previewMirror.MemberCount;
            for (int m = 0; m < 8; m++)
            {
                arr.LogicalMemberBays[m] = MsrStorageArrayMath.UnpackSignedNibble(previewMirror.PackedLogicalBays, m);
                arr.LastKnownMemberTiers[m] = MsrStorageArrayMath.UnpackUnsignedNibble(previewMirror.PackedLastKnownTiers, m);
            }

            if (hasHostedVolumes && newMode != MsrRaidMode.Jbod)
            {
                // Widen every hosted contract & RVOL extent on this server to full striped array (0xFF)
                for (int ci = 0; ci < MsrHypervisorContext.ActiveContracts.Count; ci++)
                {
                    var exts = MsrHypervisorContext.ActiveContracts[ci].VolumeExtents;
                    for (int ei = 0; ei < exts.Count; ei++)
                        if (exts[ei].StorageRefId == srv.ReferenceId) exts[ei].BayMask = 0xFF;
                }
                foreach (var kv in MsrHypervisorContext.RdVolumeExtentsByGroup)
                {
                    var rlist = kv.Value;
                    if (rlist == null) continue;
                    for (int ei = 0; ei < rlist.Count; ei++)
                        if (rlist[ei].StorageRefId == srv.ReferenceId) rlist[ei].BayMask = 0xFF;
                }

                float initGb = MsrStorageArrayMath.ComputeRebuildTotalGb(arr.LiveUsedTb);
                if (initGb > 0.01f)
                {
                    arr.RebuildingBayIndex = MsrStorageArrayState.ParityInitRebuildIndex;
                    arr.RebuildingDriveRefId = 0L;
                    arr.RebuildDoneGb = 0f;
                    arr.RebuildTotalGb = initGb;
                    arr.IsProactiveRebuild = true;
                }
            }
            else
            {
                MsrStorageRebuildService.StartVdevFormatInit(arr);
            }

            MsrHypervisorContext.RdEvacuatedStorageRefIds.Remove(srv.ReferenceId);
            MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(arr, MsrStorageArrayService.BayTierScratch, MsrStorageArrayService.BayOccScratch, MsrStorageArrayService.BayHealthyScratch);
            MsrStorageArrayService.PushMirrorIfChanged(srv, arr, srv.IsHostedRackOnline());
            MsrHypervisorContext.StateRevision++;
            feedback = arr.IsVdevFormatInit
                ? $"Initializing '{srv.DisplayName}' as {MsrStorageArrayMath.FormatRaidGeometryShort(newMode, arr.MemberCount)} — formatting VDEV."
                : arr.IsParityInitRebuild
                    ? $"Initialized {MsrStorageArrayMath.FormatRaidModeShort(newMode)} in-place on '{srv.DisplayName}' — building parity/mirrors."
                    : $"Configured '{srv.DisplayName}' as {MsrStorageArrayMath.FormatRaidGeometryShort(newMode, arr.MemberCount)} ({MsrHardwareSpecs.FormatStorageTb(arr.UsableTb)} usable).";
            return true;
        }

        public static bool TrySetHotSpare(MsrStorageServer srv, int bayIdx, out string feedback)
        {
            if (srv == null || srv.IsBeingDestroyed)
            {
                feedback = "Storage Server not found.";
                return false;
            }

            MsrStorageArrayState arr = MsrHypervisorContext.GetOrCreateStorageArray(srv.ReferenceId);
            MsrStorageArrayService.ReadServerSlots(srv, arr);
            MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(arr, MsrStorageArrayService.BayTierScratch, MsrStorageArrayService.BayOccScratch, MsrStorageArrayService.BayHealthyScratch);

            if (bayIdx == -1)
            {
                arr.SpareBayIndex = -1;
                arr.SpareDelaySec = 0f;
                arr.AutoAssignReplacementAsSpare = false;
                MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(arr, MsrStorageArrayService.BayTierScratch, MsrStorageArrayService.BayOccScratch, MsrStorageArrayService.BayHealthyScratch);
                MsrStorageArrayService.PushMirrorIfChanged(srv, arr, srv.IsHostedRackOnline());
                MsrHypervisorContext.StateRevision++;
                feedback = $"Cleared Hot Spare on '{srv.DisplayName}'.";
                return true;
            }

            long scopeId = 0L;
            if (srv.TryGetMountedRack(out MsrRack12U rack) && rack != null)
                scopeId = MsrHypervisorContext.GetNetworkScopeId(rack.DataCableNetwork, rack);
            float thinRatio = MsrHypervisorContext.GetGroupSanThinRatio(scopeId, srv.GroupName);

            if (!MsrStorageTopologyMath.TryPreviewAssignHotSpare(
                    arr, bayIdx, thinRatio,
                    MsrStorageArrayService.BayTierScratch, MsrStorageArrayService.BayOccScratch, MsrStorageArrayService.BayHealthyScratch,
                    out MsrStorageUnitArrayMirror spareMirror,
                    out _,
                    out bool shrinksMembers,
                    out feedback))
            {
                return false;
            }

            if (shrinksMembers)
            {
                arr.MemberCount = spareMirror.MemberCount;
                for (int m = 0; m < 8; m++)
                {
                    arr.LogicalMemberBays[m] = MsrStorageArrayMath.UnpackSignedNibble(spareMirror.PackedLogicalBays, m);
                    arr.LastKnownMemberTiers[m] = MsrStorageArrayMath.UnpackUnsignedNibble(spareMirror.PackedLastKnownTiers, m);
                }

                float reshapeGb = MsrStorageArrayMath.ComputeRebuildTotalGb(arr.LiveUsedTb);
                if (reshapeGb > 0.01f)
                {
                    arr.RebuildingBayIndex = MsrStorageArrayState.ParityInitRebuildIndex;
                    arr.RebuildingDriveRefId = 0L;
                    arr.RebuildDoneGb = 0f;
                    arr.RebuildTotalGb = reshapeGb;
                    arr.IsProactiveRebuild = true;
                }
            }

            arr.SpareBayIndex = (sbyte)bayIdx;
            arr.SpareDelaySec = 0f;
            arr.AutoAssignReplacementAsSpare = true;
            MsrHypervisorContext.RdEvacuatedStorageRefIds.Remove(srv.ReferenceId);
            MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(arr, MsrStorageArrayService.BayTierScratch, MsrStorageArrayService.BayOccScratch, MsrStorageArrayService.BayHealthyScratch);
            MsrStorageArrayService.PushMirrorIfChanged(srv, arr, srv.IsHostedRackOnline());
            MsrHypervisorContext.StateRevision++;
            feedback = shrinksMembers
                ? $"Released Bay {bayIdx + 1} as standby Hot Spare on '{srv.DisplayName}' ({MsrStorageArrayMath.FormatRaidGeometryShort(arr.Mode, arr.MemberCount)} · {MsrHardwareSpecs.FormatStorageTb(arr.UsableTb)} usable)."
                : $"Assigned Bay {bayIdx + 1} as standby Hot Spare on '{srv.DisplayName}' (idle watts only, 0 wear).";
            return true;
        }

        public static bool TryResyncFailedVolume(int contractId, out string feedback)
        {
            MsrActiveContract c = MsrHypervisorContext.FindActiveContract(contractId);
            if (c == null)
            {
                feedback = "Contract not found.";
                return false;
            }
            if (!c.HasAnyVolumeNeedingResync)
            {
                feedback = $"'{c.Title}' does not require volume resync.";
                return false;
            }

            // Verify there is at least one healthy online Storage Server in c.GroupName
            long scopeId = 0L;
            foreach (MsrRack12U rack in MsrRack12U.ActiveRacks)
            {
                if (rack != null && !rack.IsBeingDestroyed && !rack.IsCursor && rack.ReferenceId == c.AnchorRackRefId)
                {
                    scopeId = MsrHypervisorContext.GetNetworkScopeId(rack.DataCableNetwork, rack);
                    break;
                }
            }

            var healthyStorage = new List<IMsrStorageHost>(8);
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
                        MsrHypervisorContext.GetHostMaintenanceState(srv.ReferenceId) == MsrHostMaintenanceState.Active &&
                        string.Equals(MsrServerGroups.SanitizeGroupName(srv.GroupName), c.GroupName, StringComparison.OrdinalIgnoreCase))
                    {
                        MsrStorageArrayService.EnsureArrayEvaluatedForCommand(srv);
                        MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(srv.ReferenceId);
                        if (arr != null && arr.Health != MsrArrayHealth.Offline && arr.UsableTb > 0.01f)
                            healthyStorage.Add(srv);
                    }
                }
            }

            if (healthyStorage.Count == 0)
            {
                feedback = $"No healthy online Storage Server in '{c.GroupName}' — replace failed SSDs first.";
                return false;
            }

            float thinRatio = MsrHypervisorContext.GetGroupSanThinRatio(scopeId, c.GroupName);
            float projLiveTb = Math.Max(0.1f, Math.Min(c.TotalStorageTb, Math.Max(c.TotalLiveStorageTb, c.TotalStorageTb * 0.45f)));
            c.VolumeExtents.Clear();
            MsrStorageVolumeScheduler.BindExtentsForGroup(
                c.VolumeExtents, healthyStorage, Math.Max(0.1f, c.TotalStorageTb), thinRatio,
                liveTb: projLiveTb, reserveImmediately: true, preferredPath: c.Path,
                scopeId: scopeId, groupName: c.GroupName,
                preferredPoolName: c.PreferredStoragePool,
                estIoGbps: Math.Max(0.25f, c.TotalStorageIoGbps));

            // Clean up any interrupted live migration so MigrationDestExtents never stay orphaned on a destination cluster
            if (c.Phase == MsrContractPhase.Migrating || c.MigrationDestExtents.Count > 0 || !string.IsNullOrEmpty(c.MigratingToGroup))
            {
                c.MigratingToGroup = string.Empty;
                c.MigratingToPool = string.Empty;
                c.MigratingToScopeId = 0L;
                c.MigratingToVlanId = 1;
                c.MigrationTotalGb = 0f;
                c.MigrationDoneGb = 0f;
                c.LastMigrationRateGBps = 0f;
                c.MigrationBottleneck = string.Empty;
                c.MigrationDestExtents.Clear();
            }

            // Clear any pending Stage 2 replica failover flags once explicit WAN resync takes over
            c.AwaitingReplicaFailover = false;
            c.IsReplicaLanRestore = false;
            c.ReplicaFailoverCutoverRemainingSec = 0f;

            // If contract is already Terminating (offboarding), rebinding healthy storage lets offboard WAN export finish without resurrecting it!
            if (c.Phase == MsrContractPhase.Terminating)
            {
                c.LastTransferRateGBps = 0f;
                c.TransferBottleneck = c.IsInOffboardNotice ? "Notice period active..." : "Resuming WAN offboard export...";
                c.HealthNote = c.IsInOffboardNotice
                    ? "Volume rebound onto healthy SAN — notice period continuing"
                    : "Volume rebound onto healthy SAN — resuming WAN offboard export...";
                MsrHypervisorContext.StateRevision++;
                feedback = $"Rebound '{c.Title}' onto healthy storage in '{c.GroupName}' so offboarding can complete.";
                return true;
            }

            // Batch jobs roll uncheckpointed progress (or interrupted Upload phase) back to their last persisted checkpoint before WAN resync
            if (c.Mode == MsrWorkloadMode.BatchJob)
            {
                c.BatchProgressUnits = Math.Min(c.BatchProgressUnits, c.BatchLastCheckpointUnits);
                c.BatchFaultDebounceSec = 0f;
                c.BatchRolledBackThisOutage = false;
            }

            float recoveryGb = Math.Max(4f, (c.InitialDownloadGb > 0.1f ? c.InitialDownloadGb : c.ComputeMigrationPayloadGb()) * 0.35f);
            c.Phase = MsrContractPhase.Downloading;
            c.TransferDoneGb = 0f;
            c.TransferTotalGb = recoveryGb;
            c.LastTransferRateGBps = 0f;
            c.TransferBottleneck = "WAN recovery queued...";
            c.HealthNote = $"Resyncing lost volume from WAN ({recoveryGb:F1} GB recovery)...";
            for (int v = 0; v < c.Vms.Count; v++)
            {
                c.Vms[v].DownloadTotalGb = 0f;
                c.Vms[v].DownloadDoneGb = 0f;
                c.Vms[v].Status = MsrVmStatus.Downloading;
                c.Vms[v].StatusNote = "Recovering volume from WAN";
            }

            MsrHypervisorContext.StateRevision++;
            feedback = $"Resyncing '{c.Title}' ({recoveryGb:F1} GB from WAN) onto healthy storage in '{c.GroupName}'.";
            return true;
        }

        public static bool ExecuteBatchStorageAction(
            MsrBatchStorageOp op,
            int modeOrArg,
            IReadOnlyList<MsrStorageServer> targets,
            out int changedCount,
            out int skippedCount,
            out string feedback)
        {
            changedCount = 0;
            skippedCount = 0;
            feedback = "No target Storage Servers selected.";
            if (targets == null || targets.Count == 0) return false;

            string lastReason = string.Empty;
            float totalUsableTb = 0f;

            // Two-pass batch Maintenance Drain: pre-fence ALL active target servers and cancel any incoming moves
            // targeting them BEFORE starting evacuations, so target #1 never evacuates data onto target #2..N!
            if (op == MsrBatchStorageOp.SetMaintenance && modeOrArg != 0)
            {
                var drainBatch = new List<MsrStorageServer>(targets.Count);
                for (int i = 0; i < targets.Count; i++)
                {
                    MsrStorageServer srv = targets[i];
                    if (srv == null || srv.IsBeingDestroyed)
                    {
                        skippedCount++;
                        continue;
                    }
                    if (MsrHypervisorContext.GetHostMaintenanceState(srv.ReferenceId) != MsrHostMaintenanceState.Active)
                    {
                        skippedCount++;
                        continue;
                    }
                    if (MsrHypervisorContext.StorageArraysByRefId.TryGetValue(srv.ReferenceId, out MsrStorageArrayState enterArr) && enterArr != null)
                    {
                        enterArr.HasPendingPoolMove = false;
                        enterArr.PendingPoolMoveTarget = string.Empty;
                    }
                    MsrHypervisorContext.MaintenanceHosts[srv.ReferenceId] = new MsrHostMaintenanceRecord
                    {
                        HostRefId = srv.ReferenceId,
                        State = MsrHostMaintenanceState.Draining,
                        DrainElapsedSec = 0f,
                        DrainDurationSec = 1.0f
                    };
                    MsrHypervisorContext.RdEvacuatedStorageRefIds.Add(srv.ReferenceId);
                    MsrStorageMigrationService.CancelIncomingMovesToServer(srv.ReferenceId);
                    drainBatch.Add(srv);
                }

                for (int i = 0; i < drainBatch.Count; i++)
                {
                    MsrStorageServer srv = drainBatch[i];
                    if (MsrContractCommandService.SetHostMaintenance(srv.ReferenceId, true, srv.GroupName, out string rsn))
                        changedCount++;
                    else
                    {
                        skippedCount++;
                        if (!string.IsNullOrEmpty(rsn)) lastReason = rsn;
                    }
                }
            }

            for (int i = 0; i < targets.Count; i++)
            {
                if (op == MsrBatchStorageOp.SetMaintenance && modeOrArg != 0)
                    break;
                MsrStorageServer srv = targets[i];
                if (srv == null || srv.IsBeingDestroyed)
                {
                    skippedCount++;
                    continue;
                }

                switch (op)
                {
                    case MsrBatchStorageOp.SetRaidMode:
                    {
                        var targetMode = (MsrRaidMode)Mathf.Clamp(modeOrArg, 0, 3);
                        MsrStorageArrayState arr = MsrHypervisorContext.GetOrCreateStorageArray(srv.ReferenceId);
                        MsrStorageArrayService.ReadServerSlots(srv, arr);
                        MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(arr, MsrStorageArrayService.BayTierScratch, MsrStorageArrayService.BayOccScratch, MsrStorageArrayService.BayHealthyScratch);
                        if (arr.Mode == targetMode)
                        {
                            skippedCount++;
                            totalUsableTb += arr.UsableTb;
                            continue;
                        }
                        if (TrySetArrayMode(srv, targetMode, out string rsn))
                        {
                            changedCount++;
                            totalUsableTb += arr.UsableTb;
                        }
                        else
                        {
                            skippedCount++;
                            lastReason = rsn;
                        }
                        break;
                    }

                    case MsrBatchStorageOp.AutoAssignHotSpare:
                    {
                        MsrStorageArrayState arr = MsrHypervisorContext.GetOrCreateStorageArray(srv.ReferenceId);
                        MsrStorageArrayService.ReadServerSlots(srv, arr);
                        MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(arr, MsrStorageArrayService.BayTierScratch, MsrStorageArrayService.BayOccScratch, MsrStorageArrayService.BayHealthyScratch);
                        long scopeId = 0L;
                        if (srv.TryGetMountedRack(out MsrRack12U rack) && rack != null)
                            scopeId = MsrHypervisorContext.GetNetworkScopeId(rack.DataCableNetwork, rack);
                        float thinRatio = MsrHypervisorContext.GetGroupSanThinRatio(scopeId, srv.GroupName);

                        if (MsrStoragePlacementMath.TryChooseAutoHotSpareBay(
                                arr, thinRatio, MsrStorageArrayService.BayTierScratch, MsrStorageArrayService.BayOccScratch, MsrStorageArrayService.BayHealthyScratch,
                                out int bayIdx, out _, out _, out string rsn) &&
                            TrySetHotSpare(srv, bayIdx, out rsn))
                        {
                            changedCount++;
                        }
                        else
                        {
                            skippedCount++;
                            if (!string.IsNullOrEmpty(rsn)) lastReason = rsn;
                        }
                        break;
                    }

                    case MsrBatchStorageOp.ClearHotSpares:
                    {
                        MsrStorageArrayState arr = MsrHypervisorContext.GetOrCreateStorageArray(srv.ReferenceId);
                        if (arr.SpareBayIndex < 0)
                        {
                            skippedCount++;
                            continue;
                        }
                        if (TrySetHotSpare(srv, -1, out string rsn))
                            changedCount++;
                        else
                        {
                            skippedCount++;
                            lastReason = rsn;
                        }
                        break;
                    }

                    case MsrBatchStorageOp.SetMaintenance:
                    {
                        bool enter = modeOrArg != 0;
                        MsrHostMaintenanceState cur = MsrHypervisorContext.GetHostMaintenanceState(srv.ReferenceId);
                        if ((enter && cur != MsrHostMaintenanceState.Active) || (!enter && cur == MsrHostMaintenanceState.Active))
                        {
                            skippedCount++;
                            continue;
                        }
                        if (MsrContractCommandService.SetHostMaintenance(srv.ReferenceId, enter, srv.GroupName, out string rsn))
                            changedCount++;
                        else
                        {
                            skippedCount++;
                            lastReason = rsn;
                        }
                        break;
                    }
                }
            }

            if (changedCount > 0)
            {
                MsrHypervisorContext.TickAccumulator = MsrHypervisorContext.TickIntervalSeconds;
                MsrHypervisorContext.StateRevision++;
                MsrHypervisorContext.RequestImmediateNetworkSync();

                string skipSuffix = skippedCount > 0 ? $" ({skippedCount} skipped)" : string.Empty;
                switch (op)
                {
                    case MsrBatchStorageOp.SetRaidMode:
                        feedback = $"Configured {MsrStorageArrayMath.FormatRaidModeShort((MsrRaidMode)Mathf.Clamp(modeOrArg, 0, 3))} on {changedCount} Storage Server(s) ({MsrHardwareSpecs.FormatStorageTb(totalUsableTb)} usable){skipSuffix}.";
                        break;
                    case MsrBatchStorageOp.AutoAssignHotSpare:
                        feedback = $"Assigned standby Hot Spare on {changedCount} OpenZFS VDEV(s){skipSuffix}.";
                        break;
                    case MsrBatchStorageOp.ClearHotSpares:
                        feedback = $"Cleared Hot Spares on {changedCount} Storage Server(s){skipSuffix}.";
                        break;
                    case MsrBatchStorageOp.SetMaintenance:
                        feedback = modeOrArg != 0
                            ? $"Entered Maintenance / Drain on {changedCount} Storage Server(s){skipSuffix}."
                            : $"Exited Maintenance Mode on {changedCount} Storage Server(s){skipSuffix}.";
                        break;
                }
                return true;
            }

            feedback = !string.IsNullOrEmpty(lastReason)
                ? lastReason
                : "All target Storage Servers already match the requested configuration.";
            return false;
        }
    }
}
