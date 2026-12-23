using System;
using System.Collections.Generic;
using Assets.Scripts;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// VDEV format/init workflows, zpool topology synchronization, hot-spare promotion, and online resilvering.
    /// </summary>
    internal static class MsrStorageRebuildService
    {
        internal static float ComputeMemberRawTb(MsrStorageArrayState arr)
        {
            if (arr == null) return 0f;
            float rawTb = 0f;
            if (arr.Mode == MsrRaidMode.Jbod)
            {
                for (int b = 0; b < 8; b++)
                {
                    if (MsrStorageArrayService.BayOccScratch[b] && MsrStorageArrayService.BayHealthyScratch[b] && b != arr.SpareBayIndex)
                        rawTb += MsrStorageArrayMath.GetDriveCapacityTb(MsrStorageArrayService.BayTierScratch[b]);
                }
                return rawTb;
            }
            int n = arr.MemberCount > 8 ? 8 : arr.MemberCount;
            for (int m = 0; m < n; m++)
            {
                sbyte b = arr.LogicalMemberBays[m];
                if (b >= 0 && b < 8 && MsrStorageArrayService.BayOccScratch[b] && MsrStorageArrayService.BayHealthyScratch[b])
                    rawTb += MsrStorageArrayMath.GetDriveCapacityTb(MsrStorageArrayService.BayTierScratch[b]);
            }
            return rawTb;
        }

        internal static void StartVdevFormatInit(MsrStorageArrayState arr)
        {
            if (arr == null) return;
            float fmtGb = MsrStorageArrayMath.ComputeVdevFormatTotalGb(ComputeMemberRawTb(arr), arr.Mode);
            if (fmtGb > 0.01f)
            {
                arr.RebuildingBayIndex = MsrStorageArrayState.VdevFormatInitIndex;
                arr.RebuildingDriveRefId = 0L;
                arr.RebuildDoneGb = 0f;
                arr.RebuildTotalGb = fmtGb;
                arr.IsProactiveRebuild = false;
                arr.LastRebuildRateGBps = 0f;
            }
            else
            {
                arr.RebuildingBayIndex = -1;
                arr.RebuildingDriveRefId = 0L;
                arr.RebuildDoneGb = 0f;
                arr.RebuildTotalGb = 0f;
                arr.IsProactiveRebuild = false;
                arr.LastRebuildRateGBps = 0f;
            }
        }

        internal static bool TryAutoSyncVdevToPoolMode(
            MsrStorageServer srv,
            MsrStorageArrayState arr,
            long scopeId,
            MsrRaidMode targetMode,
            bool startFormatInit = false)
        {
            if (srv == null || arr == null) return false;
            float thinRatio = MsrHypervisorContext.GetGroupSanThinRatio(scopeId, srv.GroupName);
            bool wasOffline = arr.Health == MsrArrayHealth.Offline;
            bool wasOfflineOrEmpty = wasOffline || arr.Health == MsrArrayHealth.Empty;
            bool wasFormatting = arr.IsVdevFormatInit;
            bool inMaint = MsrHypervisorContext.GetHostMaintenanceState(srv.ReferenceId) == MsrHostMaintenanceState.InMaintenance;

            // If recovering a faulted VDEV outside Maintenance Mode, route through HandleServerDataLoss so Stage 3 HA
            // survival, Stage 2 interception, and breach rules are honored cleanly without bypass.
            if (wasOffline && !inMaint)
                MsrStorageArrayService.HandleServerDataLoss(srv.ReferenceId, srv.HostDisplayName, MsrStorageDataLossCause.VdevFaultInPlace, 0xFF);
            else if (wasOfflineOrEmpty && inMaint)
                MsrStorageHaHealService.MarkReplicaDirtyForShelf(srv.ReferenceId);

            bool ignoreStaleUsed = wasOfflineOrEmpty && !inMaint;
            float previewLiveTb = ignoreStaleUsed ? 0f : (arr.LiveUsedTb + arr.PendingIncomingLiveTb);
            float previewAllocTb = ignoreStaleUsed ? 0f : arr.AllocatedTb;
            int previewVolCount = ignoreStaleUsed ? 0 : arr.HostedVolumeCount;

            if (!MsrStorageTopologyMath.TryPreviewSetArrayMode(
                    arr.Mode, targetMode, arr.SpareBayIndex,
                    previewLiveTb, previewAllocTb, previewVolCount, thinRatio,
                    MsrStorageArrayService.BayTierScratch, MsrStorageArrayService.BayOccScratch, MsrStorageArrayService.BayHealthyScratch,
                    out MsrStorageUnitArrayMirror previewMirror,
                    out _,
                    out _,
                    allowPoolOnlineReshape: true))
            {
                return false;
            }

            bool hasLiveData = !ignoreStaleUsed && arr.LiveUsedTb > 0.05f;
            bool modeChanged = arr.Mode != targetMode;
            bool modeOrWidthChanged = modeChanged || arr.MemberCount != previewMirror.MemberCount || wasOfflineOrEmpty || startFormatInit;
            if (!modeOrWidthChanged)
                return false;

            arr.Mode = targetMode;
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

            if (wasOfflineOrEmpty && !inMaint)
                MsrHypervisorContext.RdEvacuatedStorageRefIds.Remove(srv.ReferenceId);

            // Compute exact BayMask for hosted extents: 0xFF for RAIDZ/Mirrors, or active healthy bay bitmask for Stripe (JBOD)
            // so converting RAIDZ/Mirrors -> Stripe on <8-bay shelves NEVER leaves empty bay bits set in ext.BayMask!
            byte targetExtentMask = 0xFF;
            if (targetMode == MsrRaidMode.Jbod)
            {
                byte activeMask = 0;
                for (int b = 0; b < 8; b++)
                {
                    if (MsrStorageArrayService.BayOccScratch[b] && MsrStorageArrayService.BayHealthyScratch[b])
                        activeMask |= (byte)(1 << b);
                }
                targetExtentMask = activeMask != 0 ? activeMask : (byte)0xFF;
            }

            for (int ci = 0; ci < MsrHypervisorContext.ActiveContracts.Count; ci++)
            {
                MsrActiveContract ac = MsrHypervisorContext.ActiveContracts[ci];
                UpdateExtentListBayMasksForServer(ac.VolumeExtents, srv.ReferenceId, targetExtentMask);
                UpdateExtentListBayMasksForServer(ac.MigrationDestExtents, srv.ReferenceId, targetExtentMask);
            }
            foreach (var kv in MsrHypervisorContext.RdVolumeExtentsByGroup)
                UpdateExtentListBayMasksForServer(kv.Value, srv.ReferenceId, targetExtentMask);

            if (hasLiveData && targetMode != MsrRaidMode.Jbod)
            {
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
            else if (!hasLiveData && (startFormatInit || modeChanged || wasOfflineOrEmpty || wasFormatting))
            {
                // OpenZFS VDEV formatting / initialization (zpool initialize): takes realistic NVMe time before coming online
                StartVdevFormatInit(arr);
            }
            else
            {
                arr.RebuildingBayIndex = -1;
                arr.RebuildingDriveRefId = 0L;
                arr.RebuildDoneGb = 0f;
                arr.RebuildTotalGb = 0f;
                arr.IsProactiveRebuild = false;
            }

            MsrStorageArrayMath.EvaluateArrayCapacityAndHealth(arr, MsrStorageArrayService.BayTierScratch, MsrStorageArrayService.BayOccScratch, MsrStorageArrayService.BayHealthyScratch);
            MsrHypervisorContext.StateRevision++;
            return true;
        }

        private static void UpdateExtentListBayMasksForServer(List<MsrVolumeExtent> extents, long serverRefId, byte targetMask)
        {
            if (extents == null) return;
            for (int ei = 0; ei < extents.Count; ei++)
            {
                MsrVolumeExtent ext = extents[ei];
                if (ext.StorageRefId == serverRefId) ext.BayMask = targetMask;
                if (ext.Replica1StorageRefId == serverRefId) ext.Replica1BayMask = targetMask;
                if (ext.Replica2StorageRefId == serverRefId) ext.Replica2BayMask = targetMask;
            }
        }

        public static bool TrySetPoolVdevTopology(
            long scopeId,
            string groupName,
            string poolName,
            MsrRaidMode newMode,
            out string feedback)
        {
            string cleanGroup = MsrServerGroups.SanitizeGroupName(groupName);
            string cleanPool = MsrStorageArrayMath.SanitizePoolName(poolName);
            string dispPool = MsrStorageArrayMath.FormatPoolDisplayName(cleanPool);
            string modeLabel = MsrStorageArrayMath.FormatRaidModeShort(newMode);

            if (string.IsNullOrEmpty(cleanGroup))
            {
                feedback = "Invalid cluster name.";
                return false;
            }

            MsrRaidMode currentPoolMode = MsrHypervisorContext.GetStoragePoolVdevMode(scopeId, cleanGroup, cleanPool);

            // Collect VDEV shelves in this zpool and enforce OpenZFS rule: topology cannot be changed while ZVOLs are hosted!
            float sumPoolLiveTb = 0f;
            float sumProjUsableTb = 0f;
            int shelfCount = 0;
            int underWidthCount = 0;
            int hostedVolSum = 0;
            bool anyHostedData = false;
            bool anyLiveResilver = false;
            var poolServers = new List<MsrStorageServer>(16);

            foreach (MsrRack12U rack in MsrRack12U.ActiveRacks)
            {
                if (rack == null || rack.IsBeingDestroyed || rack.IsCursor) continue;
                long rScope = MsrHypervisorContext.GetNetworkScopeId(rack.DataCableNetwork, rack);
                if (scopeId > 0L && rScope != scopeId) continue;
                var structs = rack.RailBoard?.Structures;
                if (structs == null) continue;
                for (int i = 0; i < structs.Count; i++)
                {
                    if (!(structs[i] is MsrStorageServer srv) || srv.IsBeingDestroyed) continue;
                    if (!string.Equals(MsrServerGroups.SanitizeGroupName(srv.GroupName), cleanGroup, StringComparison.OrdinalIgnoreCase))
                        continue;
                    MsrStorageArrayState arr = MsrHypervisorContext.GetOrCreateStorageArray(srv.ReferenceId);
                    if (!string.Equals(MsrStorageArrayMath.SanitizePoolName(arr.PoolName), cleanPool, StringComparison.OrdinalIgnoreCase))
                        continue;

                    shelfCount++;
                    poolServers.Add(srv);
                    sumPoolLiveTb += arr.LiveUsedTb;
                    hostedVolSum += arr.HostedVolumeCount;
                    if (arr.LiveUsedTb > 0.01f || arr.AllocatedTb > 0.01f || arr.HostedVolumeCount > 0 ||
                        arr.HasMovingVolume || MsrHypervisorContext.HasStorageAllocatedVolumes(srv.ReferenceId))
                    {
                        anyHostedData = true;
                    }
                    if (arr.IsAnyRebuildActive && !arr.IsVdevFormatInit)
                        anyLiveResilver = true;

                    MsrStorageArrayService.ReadServerSlots(srv, arr, forceUnityRead: true);

                    int healthy = 0;
                    for (int b = 0; b < 8; b++)
                        if (MsrStorageArrayService.BayOccScratch[b] && MsrStorageArrayService.BayHealthyScratch[b] && (arr.EvictedFailedBayMask & (1 << b)) == 0) healthy++;

                    if (healthy < MsrStorageArrayMath.GetMinLogicalMembers(newMode))
                        underWidthCount++;

                    MsrRaidMode effMode = MsrStorageTopologyMath.ResolveBestAchievableVdevMode(newMode, healthy);
                    if (MsrStorageTopologyMath.TryPreviewSetArrayMode(
                            arr.Mode, effMode, arr.SpareBayIndex,
                            0f, 0f, 0, 1.0f,
                            MsrStorageArrayService.BayTierScratch, MsrStorageArrayService.BayOccScratch, MsrStorageArrayService.BayHealthyScratch,
                            out _, out float projTb, out _, allowPoolOnlineReshape: true))
                    {
                        sumProjUsableTb += projTb;
                    }
                    else
                    {
                        sumProjUsableTb += arr.UsableTb;
                    }
                }
            }

            if (currentPoolMode != newMode && anyHostedData)
            {
                string volInfo = sumPoolLiveTb > 0.01f
                    ? $"{MsrHardwareSpecs.FormatStorageTb(sumPoolLiveTb)} live data"
                    : $"{Math.Max(1, hostedVolSum)} hosted ZVOL(s)";
                feedback = $"Cannot reformat '{dispPool}' to {modeLabel}: zpool holds {volInfo}. Drain '{dispPool}' to another zpool or evacuate ZVOLs first.";
                return false;
            }
            if (currentPoolMode != newMode && anyLiveResilver)
            {
                feedback = $"Cannot reformat '{dispPool}' to {modeLabel} while a VDEV is actively resilvering.";
                return false;
            }

            if (!MsrHypervisorContext.SetStoragePoolVdevMode(scopeId, cleanGroup, cleanPool, newMode))
            {
                feedback = $"Maximum of {MsrVeClusterConfig.MaxStoragePoolsPerCluster} ZFS pools reached in '{cleanGroup}'.";
                return false;
            }

            int formatting = 0;
            for (int i = 0; i < poolServers.Count; i++)
            {
                MsrStorageServer srv = poolServers[i];
                MsrStorageArrayState arr = MsrHypervisorContext.GetOrCreateStorageArray(srv.ReferenceId);
                if ((arr.IsAnyRebuildActive && !arr.IsVdevFormatInit) || arr.Health == MsrArrayHealth.Degraded)
                    continue;
                if (arr.Health != MsrArrayHealth.Offline && arr.ActiveLogicalFaults > 0)
                    continue;
                MsrStorageArrayService.ReadServerSlots(srv, arr, forceUnityRead: true);
                int healthy = 0;
                int failed = 0;
                for (int b = 0; b < 8; b++)
                {
                    if (!MsrStorageArrayService.BayOccScratch[b]) continue;
                    if (MsrStorageArrayService.BayHealthyScratch[b] && (arr.EvictedFailedBayMask & (1 << b)) == 0) healthy++;
                    else failed++;
                }
                if (healthy <= 0 || (arr.Health == MsrArrayHealth.Offline && failed > 0)) continue;
                MsrRaidMode effMode = MsrStorageTopologyMath.ResolveBestAchievableVdevMode(newMode, healthy);
                bool shouldFormat = currentPoolMode != newMode || arr.Mode != effMode || arr.Health == MsrArrayHealth.Offline || arr.IsVdevFormatInit;
                if (shouldFormat && TryAutoSyncVdevToPoolMode(srv, arr, scopeId, effMode, startFormatInit: true))
                {
                    MsrStorageArrayService.PushMirrorIfChanged(srv, arr, srv.IsHostedRackOnline());
                    formatting++;
                }
            }

            MsrHypervisorContext.StateRevision++;
            MsrHypervisorContext.RequestImmediateNetworkSync();
            string underNote = underWidthCount > 0 ? $" ({underWidthCount} under-width VDEV will auto-promote as SSDs are added)" : string.Empty;
            feedback = formatting > 0
                ? $"Initializing {formatting} VDEV(s) in '{dispPool}' as {modeLabel} ({MsrHardwareSpecs.FormatStorageTb(sumProjUsableTb)} usable once initialization completes){underNote}."
                : $"zpool '{dispPool}' topology set to {modeLabel}{underNote}.";
            return true;
        }

        internal static bool IsSlotMissingOrFailed(MsrStorageArrayState arr, int logSlot, out bool isSeatedFailed)
        {
            isSeatedFailed = false;
            sbyte bay = arr.LogicalMemberBays[logSlot];
            if (bay < 0 || bay >= 8) return true;
            if ((arr.EvictedFailedBayMask & (1 << bay)) != 0 || !MsrStorageArrayService.BayOccScratch[bay]) return true;
            if (!MsrStorageArrayService.BayHealthyScratch[bay])
            {
                isSeatedFailed = true;
                return true;
            }
            return false;
        }

        internal static void ReconcileManualMemberReplacements(MsrStorageArrayState arr)
        {
            if (arr.IsAnyRebuildActive) return;
            int n = arr.MemberCount > 8 ? 8 : arr.MemberCount;
            for (int m = 0; m < n; m++)
            {
                if (!IsSlotMissingOrFailed(arr, m, out bool seatedFailed) || seatedFailed)
                    continue;

                // Look for an unassigned healthy SSD meeting the slot's minimum required tier (preferring proactive-pull bay first)
                byte reqTier = MsrStorageTopologyMath.GetRequiredSlotTier(arr, m, MsrStorageArrayService.BayTierScratch, MsrStorageArrayService.BayOccScratch, MsrStorageArrayService.BayHealthyScratch);
                int chosenBay = -1;
                bool proactive = false;
                for (int b = 0; b < 8; b++)
                {
                    if (!MsrStorageArrayService.BayOccScratch[b] || !MsrStorageArrayService.BayHealthyScratch[b]) continue;
                    if (b == arr.SpareBayIndex || (arr.EvictedFailedBayMask & (1 << b)) != 0) continue;
                    if (arr.IsPhysicalBayInLogicalMembers(b)) continue;
                    if (MsrStorageArrayService.BayTierScratch[b] < reqTier) continue;
                    if ((arr.ProactivePullBayMask & (1 << b)) != 0)
                    {
                        chosenBay = b;
                        proactive = true;
                        break;
                    }
                    if (chosenBay < 0) chosenBay = b;
                }

                if (chosenBay < 0) continue;

                arr.LogicalMemberBays[m] = (sbyte)chosenBay;
                arr.SpareDelaySec = 0f;
                if (proactive) arr.ProactivePullBayMask &= (byte)~(1 << chosenBay);
                else if (arr.ProactivePullBayMask != 0)
                {
                    proactive = true;
                    arr.ProactivePullBayMask = 0;
                }

                StartSingleBayRebuild(arr, chosenBay, proactive);
                break; // One rebuild at a time per array
            }
        }

        internal static bool TryImmediateSparePromotion(MsrStorageArrayState arr)
        {
            if (arr == null || arr.Mode == MsrRaidMode.Jbod || arr.SpareBayIndex < 0 || arr.IsAnyRebuildActive)
                return false;
            sbyte spareBay = arr.SpareBayIndex;
            if (spareBay >= 8 || !MsrStorageArrayService.BayOccScratch[spareBay] || !MsrStorageArrayService.BayHealthyScratch[spareBay])
            {
                arr.SpareBayIndex = -1;
                return false;
            }

            int n = arr.MemberCount > 8 ? 8 : arr.MemberCount;
            for (int m = 0; m < n; m++)
            {
                if (!IsSlotMissingOrFailed(arr, m, out bool isSeatedFailed) || !isSeatedFailed)
                    continue;
                if (MsrStorageArrayService.BayTierScratch[spareBay] < MsrStorageTopologyMath.GetRequiredSlotTier(arr, m, MsrStorageArrayService.BayTierScratch, MsrStorageArrayService.BayOccScratch, MsrStorageArrayService.BayHealthyScratch))
                    continue;

                sbyte deadBay = arr.LogicalMemberBays[m];
                if (deadBay >= 0 && deadBay < 8)
                    arr.EvictedFailedBayMask |= (byte)(1 << deadBay);

                arr.LogicalMemberBays[m] = spareBay;
                arr.SpareBayIndex = -1;
                arr.SpareDelaySec = 0f;
                arr.AutoAssignReplacementAsSpare = true;
                StartSingleBayRebuild(arr, spareBay, isProactive: false);
                return true;
            }
            return false;
        }

        internal static void TryDelayedEmptyBaySparePromotion(MsrStorageArrayState arr, float dt)
        {
            if (arr.SpareBayIndex < 0 || arr.IsAnyRebuildActive) return;
            sbyte spareBay = arr.SpareBayIndex;
            if (spareBay >= 8 || !MsrStorageArrayService.BayOccScratch[spareBay] || !MsrStorageArrayService.BayHealthyScratch[spareBay])
            {
                arr.SpareBayIndex = -1;
                arr.SpareDelaySec = 0f;
                return;
            }

            int emptySlot = -1;
            int n = arr.MemberCount > 8 ? 8 : arr.MemberCount;
            for (int m = 0; m < n; m++)
            {
                if (IsSlotMissingOrFailed(arr, m, out bool seatedFailed) && !seatedFailed &&
                    MsrStorageArrayService.BayTierScratch[spareBay] >= MsrStorageTopologyMath.GetRequiredSlotTier(arr, m, MsrStorageArrayService.BayTierScratch, MsrStorageArrayService.BayOccScratch, MsrStorageArrayService.BayHealthyScratch))
                {
                    emptySlot = m;
                    break;
                }
            }
            if (emptySlot < 0)
            {
                arr.SpareDelaySec = 0f;
                return;
            }

            if (arr.SpareDelaySec <= 0f)
                arr.SpareDelaySec = MsrStorageArrayService.EmptyBaySpareDelaySec;

            arr.SpareDelaySec = Math.Max(0f, arr.SpareDelaySec - dt);
            if (arr.SpareDelaySec > 0.001f) return;

            bool wasProactive = arr.ProactivePullBayMask != 0;
            arr.ProactivePullBayMask = 0;
            arr.LogicalMemberBays[emptySlot] = spareBay;
            arr.SpareBayIndex = -1;
            arr.SpareDelaySec = 0f;
            arr.AutoAssignReplacementAsSpare = true;
            StartSingleBayRebuild(arr, spareBay, isProactive: wasProactive);
        }

        internal static void TryAutoAssignReplacementAsSpare(MsrStorageArrayState arr)
        {
            int n = arr.MemberCount > 8 ? 8 : arr.MemberCount;
            for (int m = 0; m < n; m++)
            {
                if (IsSlotMissingOrFailed(arr, m, out _))
                    return; // Wait until all active logical members are healthy first
            }

            byte minSpareTier = MsrStorageTopologyMath.GetMinRequiredSpareTier(arr, MsrStorageArrayService.BayTierScratch, MsrStorageArrayService.BayOccScratch, MsrStorageArrayService.BayHealthyScratch);
            for (int b = 0; b < 8; b++)
            {
                if (!MsrStorageArrayService.BayOccScratch[b] || !MsrStorageArrayService.BayHealthyScratch[b]) continue;
                if ((arr.EvictedFailedBayMask & (1 << b)) != 0) continue;
                if (arr.IsPhysicalBayInLogicalMembers(b)) continue;
                if (MsrStorageArrayService.BayTierScratch[b] < minSpareTier) continue;
                arr.SpareBayIndex = (sbyte)b;
                return;
            }
        }

        internal static void StartSingleBayRebuild(MsrStorageArrayState arr, int targetBay, bool isProactive)
        {
            float totalGb = MsrStorageArrayMath.ComputeRebuildTotalGb(arr.LiveUsedTb);
            if (totalGb <= 0.01f)
            {
                // Empty array: instant 0 s initialization!
                int logSlot = arr.GetLogicalMemberSlot(targetBay);
                if (logSlot >= 0) arr.LastKnownMemberTiers[logSlot] = MsrStorageArrayService.BayTierScratch[targetBay];
                arr.RebuildingBayIndex = -1;
                arr.RebuildingDriveRefId = 0L;
                arr.RebuildDoneGb = 0f;
                arr.RebuildTotalGb = 0f;
                arr.IsProactiveRebuild = false;
                return;
            }

            arr.RebuildingBayIndex = (sbyte)targetBay;
            arr.RebuildingDriveRefId = MsrStorageArrayService.BayRefScratch[targetBay];
            arr.RebuildDoneGb = 0f;
            arr.RebuildTotalGb = totalGb;
            arr.IsProactiveRebuild = isProactive;
        }

        internal static void TickArrayRebuild(MsrStorageArrayState arr, float dt)
        {
            if (arr.Health == MsrArrayHealth.Offline)
            {
                arr.RebuildingBayIndex = -1;
                arr.RebuildingDriveRefId = 0L;
                arr.RebuildDoneGb = 0f;
                arr.RebuildTotalGb = 0f;
                arr.IsProactiveRebuild = false;
                arr.LastRebuildRateGBps = 0f;
                return;
            }

            if (!arr.IsVdevFormatInit && arr.LiveUsedTb < 0.05f)
            {
                CompleteRebuild(arr);
                return;
            }

            bool isParityInit = arr.IsParityInitRebuild;
            bool isVdevFormat = arr.IsVdevFormatInit;
            bool isWholeVdev = isParityInit || isVdevFormat;
            if (!isWholeVdev)
            {
                int rb = arr.RebuildingBayIndex;
                if (rb < 0 || rb >= 8 || !MsrStorageArrayService.BayOccScratch[rb] || !MsrStorageArrayService.BayHealthyScratch[rb] ||
                    (arr.RebuildingDriveRefId != 0L && MsrStorageArrayService.BayRefScratch[rb] != arr.RebuildingDriveRefId))
                {
                    // Unbind the logical slot so an unsynced or swapped drive can never instantly flip to Optimal!
                    if (rb >= 0 && rb < 8)
                    {
                        int logSlot = arr.GetLogicalMemberSlot(rb);
                        if (logSlot >= 0)
                            arr.LogicalMemberBays[logSlot] = -1;
                    }
                    arr.RebuildingBayIndex = -1;
                    arr.RebuildingDriveRefId = 0L;
                    arr.RebuildDoneGb = 0f;
                    arr.RebuildTotalGb = 0f;
                    arr.IsProactiveRebuild = false;
                    arr.LastRebuildRateGBps = 0f;
                    return;
                }
            }

            float survivingIoGbps = 0f;
            float targetIo = isWholeVdev ? float.MaxValue : MsrStorageArrayMath.GetDriveThroughputGbps(MsrStorageArrayService.BayTierScratch[arr.RebuildingBayIndex]);
            int n = arr.MemberCount > 8 ? 8 : arr.MemberCount;
            int healthyCount = 0;

            for (int m = 0; m < n; m++)
            {
                sbyte b = arr.LogicalMemberBays[m];
                if (b < 0 || b >= 8 || !MsrStorageArrayService.BayOccScratch[b] || !MsrStorageArrayService.BayHealthyScratch[b]) continue;
                if (!isWholeVdev && b == arr.RebuildingBayIndex) continue;
                float bIo = MsrStorageArrayMath.GetDriveThroughputGbps(MsrStorageArrayService.BayTierScratch[b]);
                survivingIoGbps += bIo;
                if (isWholeVdev && bIo < targetIo) targetIo = bIo;
                healthyCount++;
            }

            if (isVdevFormat && (healthyCount == 0 || (arr.Mode != MsrRaidMode.Jbod && healthyCount < n)))
            {
                // A member drive was pulled or failed mid-format: abort formatting cleanly
                arr.RebuildingBayIndex = -1;
                arr.RebuildingDriveRefId = 0L;
                arr.RebuildDoneGb = 0f;
                arr.RebuildTotalGb = 0f;
                arr.IsProactiveRebuild = false;
                arr.LastRebuildRateGBps = 0f;
                return;
            }

            if (survivingIoGbps <= 0.001f || healthyCount == 0) return;
            if (targetIo == float.MaxValue) targetIo = 1.0f;

            float rate = isVdevFormat
                ? Math.Max(0.25f, Math.Min(targetIo, Math.Max(targetIo * 0.50f, survivingIoGbps * 0.50f)))
                : Math.Max(0.15f, Math.Min(targetIo, survivingIoGbps * 0.50f) * (arr.IsProactiveRebuild ? 1.5f : 1.0f));
            float deltaGb = rate * dt;

            arr.LastRebuildRateGBps = rate;
            arr.RebuildDoneGb = Math.Min(arr.RebuildTotalGb, arr.RebuildDoneGb + deltaGb);
            if (isVdevFormat)
            {
                arr.LiveWriteIoGbps += rate;
            }
            else
            {
                arr.LiveReadIoGbps += rate * 0.5f;
                arr.LiveWriteIoGbps += rate * 0.5f;
            }
            arr.LiveIoGbps += rate;

            if (isVdevFormat)
            {
                // Empty VDEV formatting (zpool initialize) draws real NVMe I/O & power without penalizing SSD endurance
            }
            else if (isParityInit)
            {
                float perMember = (deltaGb * 0.5f) / healthyCount;
                for (int m = 0; m < n; m++)
                {
                    sbyte b = arr.LogicalMemberBays[m];
                    if (b >= 0 && b < 8 && MsrStorageArrayService.BayOccScratch[b] && MsrStorageArrayService.BayHealthyScratch[b])
                        arr.PendingWriteGbByBay[b] += perMember;
                }
            }
            else
            {
                arr.PendingWriteGbByBay[arr.RebuildingBayIndex] += deltaGb;
            }

            if (arr.RebuildDoneGb >= arr.RebuildTotalGb - 0.01f)
            {
                CompleteRebuild(arr);
            }
        }

        internal static void CompleteRebuild(MsrStorageArrayState arr)
        {
            int n = arr.MemberCount > 8 ? 8 : arr.MemberCount;
            for (int m = 0; m < n; m++)
            {
                sbyte b = arr.LogicalMemberBays[m];
                if (b >= 0 && b < 8 && MsrStorageArrayService.BayOccScratch[b] && MsrStorageArrayService.BayHealthyScratch[b])
                    arr.LastKnownMemberTiers[m] = MsrStorageArrayService.BayTierScratch[b];
            }
            arr.RebuildingBayIndex = -1;
            arr.RebuildingDriveRefId = 0L;
            arr.RebuildDoneGb = 0f;
            arr.RebuildTotalGb = 0f;
            arr.IsProactiveRebuild = false;
            arr.LastRebuildRateGBps = 0f;
            MsrHypervisorContext.StateRevision++;
        }
    }
}
