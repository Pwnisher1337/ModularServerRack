using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Networks;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using ModularServerRack.UI;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Authoritative player/RPC command handlers (offer refresh, accept, migrate,
    /// evacuate, change-order resolution, contract termination, and credit card transactions).
    /// </summary>
    internal static class MsrContractCommandService
    {
        public static void EnsureOffersPopulated()
        {
            MsrTenderBoardService.EnsureBoardPopulated();
        }

        public static void RefreshOffersNow()
        {
            MsrTenderBoardService.TryCreativeRerollBoard(0);
        }

        public static void RefreshOffersWithSeed(int seed)
        {
            MsrTenderBoardService.TryCreativeRerollBoard(seed);
        }

        public static bool AcceptOffer(MsrNetworkSnapshot snap, int offerId, string groupName, out string feedback)
        {
            return AcceptOffer(snap, offerId, groupName, vlanId: 1, autoCreateIsolatedVlan: false, initialVmHosts: null, initialVmPins: null, out feedback);
        }

        public static bool AcceptOffer(
            MsrNetworkSnapshot snap,
            int offerId,
            string groupName,
            int vlanId,
            bool autoCreateIsolatedVlan,
            Dictionary<int, long> initialVmHosts,
            Dictionary<int, bool> initialVmPins,
            out string feedback,
            string preferredPoolName = null,
            long dedicatedFirewallRefId = 0L)
        {
            EnsureOffersPopulated();
            MsrContractOffer offer = null;
            int offerIdx = -1;
            bool isClearanceOffer = false;

            if (offerId < 0 && MsrTradingCatalog.TryGetClearanceOfferById(offerId, out MsrContractOffer clearanceOffer, out MsrTradingRouteDef routeDef))
            {
                if (MsrTradingEngine.IsRouteCommissioned(routeDef.RouteId))
                {
                    feedback = $"'{routeDef.FactionName} — {routeDef.RouteTitle}' is already commissioned!";
                    return false;
                }
                if (!MsrTradingEngine.AreRoutePrereqsMet(routeDef))
                {
                    MsrTradingRouteDef pre = MsrTradingCatalog.FindRoute(routeDef.PrereqRouteId);
                    feedback = $"Commission '{(pre != null ? $"{pre.FactionName} ({pre.RouteTitle})" : routeDef.PrereqRouteId)}' first.";
                    return false;
                }
                if (MsrTradingEngine.FindActiveTrialContract(routeDef.RouteId) != null)
                {
                    feedback = $"A Qualification Trial for '{routeDef.FactionName}' is already running!";
                    return false;
                }
                offer = clearanceOffer;
                isClearanceOffer = true;
            }
            else
            {
                for (int i = 0; i < MsrHypervisorContext.AvailableOffers.Count; i++)
                {
                    if (MsrHypervisorContext.AvailableOffers[i].OfferId == offerId)
                    {
                        offer = MsrHypervisorContext.AvailableOffers[i];
                        offerIdx = i;
                        break;
                    }
                }
            }
            if (offer == null)
            {
                feedback = "Contract offer already accepted or expired.";
                return false;
            }

            string cleanGroup = MsrServerGroups.SanitizeGroupName(groupName);
            if (!MsrGroupAdmissionService.CanAcceptOfferStructural(snap, offer, cleanGroup, vlanId, out string reason, dedicatedFirewallRefId))
            {
                feedback = reason;
                return false;
            }

            // If offer requires a Dedicated Firewall and caller didn't pick one explicitly,
            // auto-bind the first idle online Dedicated 1U Firewall Appliance on this site if available.
            long boundDedicatedFwId = dedicatedFirewallRefId;
            if (boundDedicatedFwId == 0L && offer.RequiresDedicatedFirewall && snap != null)
            {
                boundDedicatedFwId = FindFirstIdleDedicatedFirewallOnSite(snap, offer.RequiresBlackBoxL2);
            }

            long scopeId = MsrHypervisorContext.GetNetworkScopeId(snap);
            int boundVlanId = MsrVlanConfig.ClampVlanId(vlanId);
            if (autoCreateIsolatedVlan)
            {
                MsrSiteNetworkConfig siteCfg = MsrHypervisorContext.GetOrCreateSiteNetworkConfig(scopeId);
                int newVid = siteCfg.SuggestNextVlanId();
                MsrVlanRoutingMode route = offer.RequiresBlackBoxL2
                    ? MsrVlanRoutingMode.AirGapEnclave
                    : (offer.RequiresPinFirewall ? MsrVlanRoutingMode.FirewallPin : MsrVlanRoutingMode.PublicWan);
                if (siteCfg.UpsertVlan(newVid, offer.ClientName, route, MsrVlanTenancyMode.SingleClientIsolated, 100) != null)
                    boundVlanId = newVid;
            }

            long anchorRackId = FindGroupAnchorRackId(snap, cleanGroup);
            int contractId = MsrHypervisorContext.NextContractId++;
            var usedPrefixes = MsrHypervisorContext.CollectActiveDeploymentPrefixes();
            string deployPrefix = MsrContractGenerator.BuildDeploymentPrefix(offer.ClientName, offer.Title, contractId, usedPrefixes);

            int termDays = offer.Mode == MsrWorkloadMode.SlaContinuous
                ? (isClearanceOffer
                    ? Math.Max(1, offer.TermDays)
                    : MsrCalendarAndMarketMath.ClampTermDays(
                        offer.TermDays > 0
                            ? offer.TermDays
                            : MsrCalendarAndMarketMath.InferLegacyTermDays(offer.Tier, offer.Size, offer.OfferId)))
                : 0;
            float termSec = termDays * MsrCalendarAndMarketMath.ContractDaySeconds;
            MsrBillingCadence cadence = offer.Mode == MsrWorkloadMode.SlaContinuous
                ? MsrCalendarAndMarketMath.ResolveBillingCadence(termDays)
                : MsrBillingCadence.Daily;
            float lockedMktMult = MsrGlobalMarketEngine.GetPathMarketMultiplier(offer.Path);

            var active = new MsrActiveContract
            {
                ContractId = contractId,
                Faction = MsrFactionCatalog.ResolveFaction(offer.Faction, offer.ClientName, offer.Path),
                ClientName = offer.ClientName,
                Title = offer.Title,
                VmPrefix = deployPrefix,
                StoryBrief = offer.StoryBrief ?? string.Empty,
                StoryChapterId = offer.StoryChapterId ?? string.Empty,
                StoryStage = offer.StoryStage,
                Path = offer.Path,
                Mode = offer.Mode,
                Tier = offer.Tier,
                Size = offer.Size,
                DiurnalProfile = offer.DiurnalProfile,
                MinGroupComputeHosts = offer.MinGroupComputeHosts,
                MinGroupCpuCores = offer.MinGroupCpuCores,
                MinGroupRamGb = offer.MinGroupRamGb,
                MinGroupGpuCores = offer.MinGroupGpuCores,
                MinGroupGpuVramGb = offer.MinGroupGpuVramGb,
                MinGroupStorageTb = offer.MinGroupStorageTb,
                MinGroupStorageIoGbps = offer.MinGroupStorageIoGbps,
                MaxGroupOvercommitRatio = offer.MaxGroupOvercommitRatio,
                DynamicOrchestratorTimerSec = 50f + MsrHypervisorContext.Rng.Next(35),
                DynamicTargetLoadFrac = MsrLivingVmSim.EvaluateDedicatedTargetLoadFrac(
                    offer.DiurnalProfile, contractId, MsrHypervisorContext.GetNormalizedTimeOfDay01(), 0f),
                GroupName = cleanGroup,
                PreferredStoragePool = MsrStorageArrayMath.NormalizePreferredPoolStored(preferredPoolName),
                VlanId = boundVlanId,
                MigratingToScopeId = 0L,
                MigratingToVlanId = 1,
                AnchorRackRefId = anchorRackId,
                DedicatedFirewallRefId = boundDedicatedFwId,
                IsLegacyNetworkGrace = false,
                AutoApproveScaling = false,
                MinVms = offer.MinVms,
                MaxVms = offer.MaxVms,
                MinExtraStorageTb = offer.MinExtraStorageTb,
                MaxExtraStorageTb = offer.MaxExtraStorageTb,
                CurrentExtraStorageTb = offer.StartExtraStorageTb,
                VmCpuCores = offer.VmCpuCores,
                VmRamGb = offer.VmRamGb,
                VmGpuCores = offer.VmGpuCores,
                VmGpuVramGb = offer.VmGpuVramGb,
                VmStorageTb = offer.VmStorageTb,
                VmStorageIoGbps = offer.VmStorageIoGbps,
                VmWanGbps = offer.VmWanGbps,
                MinWanTier = offer.MinWanTier,
                RequiresPinFirewall = offer.RequiresPinFirewall,
                RequiresBlackBoxL2 = offer.RequiresBlackBoxL2,
                StrictZeroThrottle = offer.StrictZeroThrottle,
                ExpansionVmDownloadGb = offer.ExpansionVmDownloadGb,
                UploadResultGb = offer.UploadResultGb,
                Phase = MsrContractPhase.Downloading,
                SlaHealth = 100f,
                InitialDownloadGb = Math.Max(1f, offer.InitialDownloadGb),
                TransferTotalGb = Math.Max(1f, offer.InitialDownloadGb),
                TransferDoneGb = 0f,
                BatchTotalUnits = offer.BatchComputeWorkUnits,
                BatchProgressUnits = 0f,
                BatchDeadlineRemainingSec = offer.BatchDeadlineSeconds,
                BatchInitialDeadlineSeconds = offer.BatchDeadlineSeconds,
                BatchLastCheckpointUnits = 0f,
                BatchForbidInterruptions = offer.BatchForbidInterruptions,
                BatchCheckpointBurstRemainingSec = 0f,
                BatchFaultDebounceSec = 0f,
                BatchRolledBackThisOutage = false,
                LiveBatchSpeedRatio = 1f,
                BasePayoutPerCycle = offer.PayoutPerCycle,
                CurrentPayoutPerCycle = offer.PayoutPerCycle,
                ReputationReward = offer.ReputationReward,
                TermDays = termDays,
                ContractTermSeconds = termSec,
                TermElapsedSeconds = 0f,
                BillingCadence = cadence,
                LockedMarketRateMultiplier = lockedMktMult,
                RenewalState = MsrRenewalState.None,
                NextScalingTimerSec = 360f + MsrHypervisorContext.Rng.Next(240),
                ClearanceRouteId = offer.ClearanceRouteId ?? string.Empty,
                HealthNote = isClearanceOffer
                    ? "Downloading Qualification Trial workload over WAN..."
                    : "Downloading initial VM images over WAN..."
            };

            for (int v = 0; v < offer.StartVms; v++)
            {
                MsrVmInstance spawned = CreateVmFromTemplate(active, MsrVmStatus.Downloading, downloadGb: 0f);
                if (initialVmHosts != null && initialVmHosts.TryGetValue(v, out long initHostId) && initHostId != 0L)
                {
                    spawned.HostComputeRefId = initHostId;
                    spawned.IsHostPinned = initialVmPins != null && initialVmPins.TryGetValue(v, out bool initPin) && initPin;
                }
                active.Vms.Add(spawned);
            }

            MsrHypervisorContext.ActiveContracts.Add(active);
            if (boundDedicatedFwId != 0L &&
                MsrFirewallEndpoints.FindActive(boundDedicatedFwId) is MsrFirewallAppliance boundFwApp)
            {
                boundFwApp.SetDedicatedMode(isDedicated: true, boundContractId: active.ContractId);
            }
            MsrStorageVolumeScheduler.BindContractExtentsFromSnapshotGroup(
                active,
                MsrHypervisorContext.GetNetworkScopeId(snap),
                cleanGroup,
                isMigrationDest: false);
            if (!isClearanceOffer && offerIdx >= 0 && offerIdx < MsrHypervisorContext.AvailableOffers.Count)
            {
                MsrHypervisorContext.AvailableOffers.RemoveAt(offerIdx);

                // Organic Tender Board: no instant slot-machine pop-in; accelerate next arrival if below soft floor
                if (MsrHypervisorContext.AvailableOffers.Count < MsrTenderBoardService.SoftMinTenders &&
                    MsrHypervisorContext.NextTenderArrivalSec > 75f)
                {
                    MsrHypervisorContext.NextTenderArrivalSec = 75f;
                }
            }

            MsrHypervisorContext.StateRevision++;
            feedback = isClearanceOffer
                ? $"Started Qualification Trial '{active.Title}' on '{cleanGroup}' (VLAN {boundVlanId}) — downloading {active.TransferTotalGb:F1} GB..."
                : $"Accepted '{active.Title}' onto '{cleanGroup}' (VLAN {boundVlanId}) — downloading {active.TransferTotalGb:F1} GB...";
            return true;
        }

        private static long FindFirstIdleDedicatedFirewallOnSite(MsrNetworkSnapshot snap, bool preferHardenedL2)
        {
            if (snap == null) return 0L;
            long fallbackId = 0L;
            for (int r = 0; r < snap.Racks.Count; r++)
            {
                var units = snap.Racks[r].Units;
                for (int u = 0; u < units.Count; u++)
                {
                    if (!(units[u].UnitRef is MsrFirewallAppliance fw) || fw.IsBeingDestroyed) continue;
                    if (!fw.IsDedicated || fw.BoundContractId > 0) continue;
                    if (!fw.IsFirewallOnline(out _)) continue;
                    if (!preferHardenedL2 || (fw.HasPin && !fw.WirelessEnabled))
                        return fw.ReferenceId;
                    if (fallbackId == 0L)
                        fallbackId = fw.ReferenceId;
                }
            }
            return fallbackId;
        }

        public static bool StartContractMigration(MsrNetworkSnapshot snap, int contractId, string destGroup, out string feedback)
        {
            return StartContractMigration(snap, snap, contractId, destGroup, destVlanId: 1, autoCreateIsolatedVlan: false, out feedback);
        }

        public static bool StartContractMigration(
            MsrNetworkSnapshot srcSnap,
            MsrNetworkSnapshot dstSnap,
            int contractId,
            string destGroup,
            int destVlanId,
            bool autoCreateIsolatedVlan,
            out string feedback,
            string destPoolName = null)
        {
            MsrActiveContract c = MsrHypervisorContext.FindActiveContract(contractId);
            if (c == null)
            {
                feedback = "Contract not found.";
                return false;
            }
            string cleanDest = MsrServerGroups.SanitizeGroupName(destGroup);
            if (!MsrGroupAdmissionService.CanMigrateContractTo(srcSnap, dstSnap, c, cleanDest, destVlanId, autoCreateIsolatedVlan, out string reason, destPoolName))
            {
                feedback = reason;
                return false;
            }

            long srcScope = MsrHypervisorContext.GetNetworkScopeId(srcSnap);
            long dstScope = MsrHypervisorContext.GetNetworkScopeId(dstSnap);
            bool crossSite = srcScope != 0L && dstScope != 0L && srcScope != dstScope;

            int targetVlan = MsrVlanConfig.ClampVlanId(destVlanId);
            if (autoCreateIsolatedVlan)
            {
                MsrSiteNetworkConfig siteCfg = MsrHypervisorContext.GetOrCreateSiteNetworkConfig(dstScope);
                int newVid = siteCfg.SuggestNextVlanId();
                MsrVlanRoutingMode route = c.RequiresBlackBoxL2
                    ? MsrVlanRoutingMode.AirGapEnclave
                    : (c.RequiresPinFirewall ? MsrVlanRoutingMode.FirewallPin : MsrVlanRoutingMode.PublicWan);
                if (siteCfg.UpsertVlan(newVid, c.ClientName, route, MsrVlanTenancyMode.SingleClientIsolated, 100) != null)
                    targetVlan = newVid;
            }

            string cleanDestPool = destPoolName != null
                ? MsrStorageArrayMath.NormalizePreferredPoolStored(destPoolName)
                : string.Empty;

            // Same-cluster VLAN re-tag (and optional zpool re-target!) happens immediately with zero VM downtime
            if (!crossSite && string.Equals(c.GroupName, cleanDest, StringComparison.OrdinalIgnoreCase))
            {
                bool vlanChanged = c.VlanId != targetVlan;
                c.VlanId = targetVlan;
                bool poolChanged = destPoolName != null &&
                                   !string.Equals(MsrStorageArrayMath.NormalizePreferredPoolStored(c.PreferredStoragePool), cleanDestPool, StringComparison.OrdinalIgnoreCase);
                if (poolChanged)
                {
                    MsrStoragePoolService.ExecuteStoragePoolAction(
                        srcScope,
                        cleanDest,
                        MsrStoragePoolOp.SetContractPool,
                        string.IsNullOrEmpty(cleanDestPool) ? "Auto" : cleanDestPool,
                        MsrPlacementPolicy.Balanced,
                        null,
                        c.ContractId,
                        out string poolFb);
                    c.HealthNote = vlanChanged
                        ? $"Re-tagged to VLAN {targetVlan} · {poolFb}"
                        : poolFb;
                    MsrHypervisorContext.StateRevision++;
                    feedback = c.HealthNote;
                    return true;
                }
                c.HealthNote = $"Re-tagged to Site VLAN {targetVlan}";
                MsrHypervisorContext.StateRevision++;
                feedback = $"Re-tagged '{c.Title}' onto VLAN {targetVlan}.";
                return true;
            }

            c.Phase = MsrContractPhase.Migrating;
            c.MigratingToGroup = cleanDest;
            c.MigratingToPool = cleanDestPool;
            c.MigratingToScopeId = crossSite ? dstScope : 0L;
            c.MigratingToVlanId = targetVlan;
            c.MigrationTotalGb = c.ComputeMigrationPayloadGb();
            c.MigrationDoneGb = 0f;
            c.LastMigrationRateGBps = 0f;
            c.MigrationBottleneck = "Initializing...";
            c.HealthNote = crossSite ? $"Tunnel migrating to '{cleanDest}' (VLAN {targetVlan})" : $"Live migrating to '{cleanDest}' (VLAN {targetVlan})";
            for (int i = 0; i < c.Vms.Count; i++)
                if (c.Vms[i].Status == MsrVmStatus.Running)
                    c.Vms[i].Status = MsrVmStatus.Migrating;

            MsrStorageVolumeScheduler.BindContractExtentsFromSnapshotGroup(c, dstScope, cleanDest, isMigrationDest: true);
            MsrHypervisorContext.StateRevision++;
            feedback = $"Live migrating '{c.Title}' ({c.MigrationTotalGb:F0} GB) -> '{cleanDest}' (VLAN {targetVlan}).";
            return true;
        }

        public static bool CancelContractMigration(int contractId, out string feedback)
        {
            MsrActiveContract c = MsrHypervisorContext.FindActiveContract(contractId);
            if (c == null || c.Phase != MsrContractPhase.Migrating)
            {
                feedback = "Contract is not currently migrating.";
                return false;
            }
            c.Phase = MsrContractPhase.Running;
            c.MigratingToGroup = string.Empty;
            c.MigratingToPool = string.Empty;
            c.MigratingToScopeId = 0L;
            c.MigratingToVlanId = 1;
            c.MigrationTotalGb = 0f;
            c.MigrationDoneGb = 0f;
            c.LastMigrationRateGBps = 0f;
            c.MigrationBottleneck = string.Empty;
            c.MigrationDestExtents.Clear();
            for (int i = 0; i < c.Vms.Count; i++)
                if (c.Vms[i].Status == MsrVmStatus.Migrating)
                    c.Vms[i].Status = MsrVmStatus.Running;
            MsrHypervisorContext.StateRevision++;
            feedback = $"Cancelled live migration of '{c.Title}'.";
            return true;
        }

        public static int ForceRecoverSplitQuorum(MsrNetworkSnapshot snap, string clusterName, out string feedback)
        {
            string clean = MsrServerGroups.SanitizeGroupName(clusterName);
            if (snap == null || string.IsNullOrEmpty(clean))
            {
                feedback = "Cluster not found.";
                return 0;
            }

            var activeHostIds = new HashSet<long>();
            for (int g = 0; g < snap.Groups.Count; g++)
            {
                if (!string.Equals(snap.Groups[g].GroupName, clean, StringComparison.OrdinalIgnoreCase)) continue;
                for (int m = 0; m < snap.Groups[g].Members.Count; m++)
                {
                    MsrGroupMemberSnapshot mem = snap.Groups[g].Members[m];
                    if (mem.Unit.IsCompute && mem.Rack != null && mem.Rack.IsOnline && !mem.Rack.IsHalted &&
                        MsrHypervisorContext.GetHostMaintenanceState(mem.Unit.ReferenceId) == MsrHostMaintenanceState.Active)
                    {
                        activeHostIds.Add(mem.Unit.ReferenceId);
                    }
                }
            }
            if (activeHostIds.Count == 0)
            {
                feedback = $"No active Compute host in '{clean}' to recover VMs onto.";
                return 0;
            }

            int recovered = 0;
            List<MsrActiveContract> list = MsrHypervisorContext.GetContractsForSnapshot(snap);
            for (int i = 0; i < list.Count; i++)
            {
                MsrActiveContract c = list[i];
                if (!string.Equals(c.GroupName, clean, StringComparison.OrdinalIgnoreCase)) continue;
                for (int v = 0; v < c.Vms.Count; v++)
                {
                    MsrVmInstance vm = c.Vms[v];
                    if (vm.Status == MsrVmStatus.Offline && !vm.IsMaintenanceParked &&
                        (vm.HostComputeRefId == 0L || !activeHostIds.Contains(vm.HostComputeRefId)))
                    {
                        MsrHypervisorContext.HaDebounceByVmId.Remove(vm.VmId);
                        vm.HostComputeRefId = 0L;
                        vm.IsHostPinned = false;
                        vm.Status = MsrVmStatus.Provisioning;
                        vm.LifecycleProgress = 0f;
                        vm.LifecycleDurationSec = vm.DirtyRecoveryRemainingSec > 0.1f ? vm.DirtyRecoveryRemainingSec : 5.0f;
                        vm.StatusNote = vm.DirtyRecoveryRemainingSec > 0.1f ? "fsck dirty-disk recovery..." : "[PIN: HA Failover] rebooting...";
                        vm.DirtyRecoveryRemainingSec = 0f;
                        recovered++;
                    }
                }
            }

            if (recovered > 0)
            {
                MsrHypervisorContext.TickAccumulator = MsrHypervisorContext.TickIntervalSeconds;
                MsrHypervisorContext.StateRevision++;
                MsrHypervisorContext.RequestImmediateNetworkSync();
                feedback = $"Recovered {recovered} offline VM(s) onto active '{clean}' hosts.";
            }
            else
            {
                feedback = $"No stranded offline VMs on '{clean}'.";
            }
            return recovered;
        }

        private static bool IsStorageServerRefId(long unitRefId, out MsrStorageServer foundSrv)
        {
            foundSrv = null;
            if (unitRefId == 0L) return false;
            if (MsrHypervisorContext.StorageServerByRefId.TryGetValue(unitRefId, out foundSrv) &&
                foundSrv != null && !foundSrv.IsBeingDestroyed)
                return true;

            foreach (MsrRack12U rack in MsrRack12U.ActiveRacks)
            {
                if (rack == null || rack.IsBeingDestroyed || rack.IsCursor) continue;
                var structs = rack.RailBoard?.Structures;
                if (structs == null) continue;
                for (int i = 0; i < structs.Count; i++)
                {
                    if (structs[i] is MsrStorageServer srv && !srv.IsBeingDestroyed && srv.ReferenceId == unitRefId)
                    {
                        foundSrv = srv;
                        return true;
                    }
                }
            }
            return MsrHypervisorContext.StorageArraysByRefId.ContainsKey(unitRefId);
        }

        private static bool HasAnyHostedContractOrRdExtents(long storageRefId)
        {
            if (MsrHypervisorContext.HasStorageAllocatedVolumes(storageRefId)) return true;
            foreach (var kv in MsrHypervisorContext.RdVolumeExtentsByGroup)
            {
                var rlist = kv.Value;
                if (rlist == null) continue;
                for (int i = 0; i < rlist.Count; i++)
                {
                    if (rlist[i].StorageRefId == storageRefId)
                        return true;
                }
            }
            return false;
        }

        public static bool SetHostMaintenance(long hostRefId, bool enter, string clusterNameHint, out string feedback)
        {
            if (hostRefId == 0L)
            {
                feedback = "Invalid host.";
                return false;
            }

            bool isStorageServer = IsStorageServerRefId(hostRefId, out MsrStorageServer storSrv);
            if (isStorageServer && string.IsNullOrEmpty(clusterNameHint) && storSrv != null)
                clusterNameHint = storSrv.GroupName;

            if (enter)
            {
                if (isStorageServer)
                {
                    if (MsrHypervisorContext.StorageArraysByRefId.TryGetValue(hostRefId, out MsrStorageArrayState enterArr) && enterArr != null)
                    {
                        enterArr.HasPendingPoolMove = false;
                        enterArr.PendingPoolMoveTarget = string.Empty;
                    }
                    // Pre-register Draining and cancel any in-flight incoming moves so nothing can land on this VDEV while evacuating
                    MsrHypervisorContext.MaintenanceHosts[hostRefId] = new MsrHostMaintenanceRecord
                    {
                        HostRefId = hostRefId,
                        State = MsrHostMaintenanceState.Draining,
                        DrainElapsedSec = 0f,
                        DrainDurationSec = 1.0f
                    };
                    MsrHypervisorContext.RdEvacuatedStorageRefIds.Add(hostRefId);
                    MsrStorageMigrationService.CancelIncomingMovesToServer(hostRefId);

                    long storScopeId = 0L;
                    if (storSrv != null && storSrv.TryGetMountedRack(out MsrRack12U storRack) && storRack != null)
                        storScopeId = MsrHypervisorContext.GetNetworkScopeId(storRack.DataCableNetwork, storRack);
                    bool haPrepared = MsrStorageHaHealService.TryPrepareHaShelfForMaintenance(
                        hostRefId, storScopeId, clusterNameHint, out bool haDegradedMaint);

                    bool hadVolumes = HasAnyHostedContractOrRdExtents(hostRefId);
                    if (hadVolumes && !haDegradedMaint)
                        MsrStorageMigrationService.TryStartMoveVolume(hostRefId, -1, 0L, -1, out _);

                    MsrStorageMigrationService.GetServerOutgoingMoveProgress(hostRefId, out int movingCnt, out float prog01);
                    if (movingCnt > 0)
                    {
                        MsrHostMaintenanceRecord rec = MsrHypervisorContext.MaintenanceHosts[hostRefId];
                        rec.State = MsrHostMaintenanceState.Draining;
                        rec.DrainElapsedSec = Mathf.Clamp01(prog01);
                        rec.DrainDurationSec = 1.0f;
                        feedback = $"Draining {movingCnt} hosted volume extent(s) via Storage vMotion before entering Maintenance...";
                    }
                    else
                    {
                        MsrHostMaintenanceRecord rec = MsrHypervisorContext.MaintenanceHosts[hostRefId];
                        rec.State = MsrHostMaintenanceState.InMaintenance;
                        rec.DrainElapsedSec = 1.0f;
                        rec.DrainDurationSec = 1.0f;
                        feedback = haDegradedMaint
                            ? "HA Storage Server entered Maintenance Mode (primaries promoted at 0s downtime; pool running degraded 1/2 until restored)."
                            : haPrepared
                                ? "HA Storage Server entered Maintenance Mode (primaries promoted at 0s downtime; replicas auto-healing onto peer)."
                                : hadVolumes
                                    ? "Storage Server entered Maintenance Mode (volumes quiesced — replace SSDs before exiting Maintenance)."
                                    : "Storage Server entered Maintenance Mode (0 volumes — safe for SSD swap, RAID format, or removal).";
                    }
                }
                else
                {
                    int liveCustCount = 0;
                    for (int i = 0; i < MsrHypervisorContext.ActiveContracts.Count; i++)
                    {
                        MsrActiveContract c = MsrHypervisorContext.ActiveContracts[i];
                        for (int v = 0; v < c.Vms.Count; v++)
                        {
                            MsrVmInstance vm = c.Vms[v];
                            if (vm.HostComputeRefId == hostRefId && vm.Status != MsrVmStatus.ShuttingDown && !vm.IsMaintenanceParked)
                                liveCustCount++;
                        }
                    }

                    if (liveCustCount == 0)
                    {
                        MsrHypervisorContext.MaintenanceHosts[hostRefId] = new MsrHostMaintenanceRecord
                        {
                            HostRefId = hostRefId,
                            State = MsrHostMaintenanceState.InMaintenance,
                            DrainElapsedSec = MsrHostMaintenanceRecord.DefaultDrainDurationSec,
                            DrainDurationSec = MsrHostMaintenanceRecord.DefaultDrainDurationSec
                        };
                        feedback = "Host entered Maintenance Mode (safe for Wrench/Screwdriver removal).";
                    }
                    else
                    {
                        MsrHypervisorContext.MaintenanceHosts[hostRefId] = new MsrHostMaintenanceRecord
                        {
                            HostRefId = hostRefId,
                            State = MsrHostMaintenanceState.Draining,
                            DrainElapsedSec = 0f,
                            DrainDurationSec = MsrHostMaintenanceRecord.DefaultDrainDurationSec
                        };
                        feedback = $"Draining {liveCustCount} live customer VM(s) over 3.0 s before entering Maintenance...";
                    }
                }
            }
            else
            {
                MsrHostMaintenanceState prevState = MsrHypervisorContext.GetHostMaintenanceState(hostRefId);
                MsrHypervisorContext.MaintenanceHosts.Remove(hostRefId);
                int cancelledMoves = 0;
                if (isStorageServer)
                {
                    MsrHypervisorContext.RdEvacuatedStorageRefIds.Remove(hostRefId);
                    if (MsrHypervisorContext.StorageArraysByRefId.TryGetValue(hostRefId, out MsrStorageArrayState exitArr) && exitArr != null)
                    {
                        exitArr.HasPendingPoolMove = false;
                        exitArr.PendingPoolMoveTarget = string.Empty;
                    }
                    if (prevState == MsrHostMaintenanceState.Draining)
                        cancelledMoves = MsrStorageMigrationService.CancelOutgoingMovesFromServer(hostRefId);
                    if (storSrv != null)
                    {
                        MsrStorageArrayService.EnsureArrayEvaluatedForCommand(storSrv);
                        MsrStorageArrayState stArr = MsrHypervisorContext.GetStorageArrayState(storSrv.ReferenceId);
                        if (stArr != null && stArr.Health == MsrArrayHealth.Offline)
                            MsrStorageCommandService.TryReinitializeFaultedVdev(storSrv, out _);
                    }
                }

                long hostScopeId = 0L;
                HashSet<long> hostScopeRackIds = null;
                if (storSrv != null && storSrv.TryGetMountedRack(out MsrRack12U storRack) && storRack != null)
                {
                    hostScopeId = MsrHypervisorContext.GetNetworkScopeId(storRack.DataCableNetwork, storRack);
                }
                else
                {
                    foreach (MsrRack12U r in MsrRack12U.ActiveRacks)
                    {
                        if (r == null || r.IsBeingDestroyed || r.IsCursor || r.RailBoard?.Structures == null) continue;
                        var st = r.RailBoard.Structures;
                        for (int si = 0; si < st.Count; si++)
                        {
                            if (st[si] is MsrRackUnit u && !u.IsBeingDestroyed)
                            {
                                if (u.ReferenceId == hostRefId)
                                {
                                    hostScopeId = MsrHypervisorContext.GetNetworkScopeId(r.DataCableNetwork, r);
                                    break;
                                }
                                if (u is IMsrComputeHostContainer cont)
                                {
                                    var bls = new List<IMsrComputeHost>(8);
                                    cont.CollectComputeHosts(bls);
                                    for (int bi = 0; bi < bls.Count; bi++)
                                    {
                                        if (bls[bi].HostRefId == hostRefId)
                                        {
                                            hostScopeId = MsrHypervisorContext.GetNetworkScopeId(r.DataCableNetwork, r);
                                            break;
                                        }
                                    }
                                    if (hostScopeId != 0L) break;
                                }
                            }
                        }
                        if (hostScopeId != 0L) break;
                    }
                }
                if (hostScopeId > 0L)
                {
                    hostScopeRackIds = new HashSet<long>();
                    foreach (MsrRack12U r in MsrRack12U.ActiveRacks)
                    {
                        if (r == null || r.IsBeingDestroyed || r.IsCursor) continue;
                        if (MsrHypervisorContext.GetNetworkScopeId(r.DataCableNetwork, r) == hostScopeId)
                            hostScopeRackIds.Add(r.ReferenceId);
                    }
                }

                string cleanHint = MsrServerGroups.SanitizeGroupName(clusterNameHint);
                int woken = 0;
                for (int i = 0; i < MsrHypervisorContext.ActiveContracts.Count; i++)
                {
                    MsrActiveContract c = MsrHypervisorContext.ActiveContracts[i];
                    if (!string.IsNullOrEmpty(cleanHint) && !string.Equals(c.GroupName, cleanHint, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (hostScopeRackIds != null && c.AnchorRackRefId != 0L && !hostScopeRackIds.Contains(c.AnchorRackRefId))
                        continue;
                    for (int v = 0; v < c.Vms.Count; v++)
                    {
                        MsrVmInstance vm = c.Vms[v];
                        if (!vm.IsMaintenanceParked) continue;
                        if (vm.HostComputeRefId != 0L &&
                            MsrHypervisorContext.GetHostMaintenanceState(vm.HostComputeRefId) != MsrHostMaintenanceState.Active)
                            continue;
                        vm.IsMaintenanceParked = false;
                        vm.Status = MsrVmStatus.Provisioning;
                        vm.LifecycleProgress = 0f;
                        vm.LifecycleDurationSec = 3.0f;
                        vm.StatusNote = "Exited Maintenance - booting...";
                        woken++;
                    }
                }
                feedback = isStorageServer
                    ? (cancelledMoves > 0
                        ? $"Cancelled Storage Drain ({cancelledMoves} volume move(s) aborted) — array returned to active SAN."
                        : woken > 0
                            ? $"Storage Server exited Maintenance Mode and resumed {woken} parked VM(s)."
                            : "Storage Server exited Maintenance Mode and rejoined active cluster SAN.")
                    : (woken > 0
                        ? $"Host exited Maintenance Mode and resumed {woken} parked VM(s)."
                        : "Host exited Maintenance Mode and rejoined active cluster pool.");
            }

            MsrHypervisorContext.TickAccumulator = MsrHypervisorContext.TickIntervalSeconds;
            MsrHypervisorContext.StateRevision++;
            MsrHypervisorContext.RequestImmediateNetworkSync();
            return true;
        }

        public static bool TryGetLivePullHazard(long unitRefId, out int liveCustomerVms, out bool isDraining)
        {
            liveCustomerVms = 0;
            isDraining = false;
            if (unitRefId == 0L) return false;
            MsrHostMaintenanceState mState = MsrHypervisorContext.GetHostMaintenanceState(unitRefId);
            if (mState == MsrHostMaintenanceState.InMaintenance) return false;
            isDraining = (mState == MsrHostMaintenanceState.Draining);
            liveCustomerVms = MsrHypervisorContext.GetHostedLiveCustVms(unitRefId);
            return liveCustomerVms > 0;
        }

        public static void NotifyRecklessHostPull(long pulledHostRefId, string hostName)
        {
            if (pulledHostRefId == 0L) return;
            MsrHostMaintenanceState prevMaint = MsrHypervisorContext.GetHostMaintenanceState(pulledHostRefId);
            MsrHypervisorContext.MaintenanceHosts.Remove(pulledHostRefId);
            MsrHypervisorContext.HostedLiveCustVmsByRefId.Remove(pulledHostRefId);

            if (!GameManager.RunSimulation || MsrHypervisorContext.WorldLoadGraceRemainingSec > 0f)
                return;
            if (prevMaint == MsrHostMaintenanceState.InMaintenance)
                return;

            string cleanHost = string.IsNullOrWhiteSpace(hostName) ? $"Host #{pulledHostRefId}" : hostName;
            bool anyAffected = false;
            for (int ci = MsrHypervisorContext.ActiveContracts.Count - 1; ci >= 0; ci--)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[ci];
                int hitCount = 0;
                for (int vi = 0; vi < c.Vms.Count; vi++)
                {
                    MsrVmInstance vm = c.Vms[vi];
                    if (vm.HostComputeRefId == pulledHostRefId &&
                        !vm.IsMaintenanceParked &&
                        (vm.Status == MsrVmStatus.Running ||
                         vm.Status == MsrVmStatus.Migrating ||
                         vm.Status == MsrVmStatus.Degraded ||
                         vm.Status == MsrVmStatus.Provisioning))
                    {
                        vm.HostComputeRefId = 0L;
                        vm.HostComputeName = string.Empty;
                        vm.HostRackName = string.Empty;
                        vm.DirtyRecoveryRemainingSec = 14f;
                        vm.Status = MsrVmStatus.Offline;
                        vm.StatusNote = "Dirty crash - awaiting fsck recovery";
                        MsrLivingVmSim.ZeroVmLiveTelemetry(vm);
                        hitCount++;
                    }
                }
                if (hitCount == 0) continue;
                anyAffected = true;

                int fine = Mathf.Clamp(Mathf.RoundToInt(c.BasePayoutPerCycle * 0.25f), 150, 2500 * c.Tier);
                int repLoss = 4 * c.Tier;
                MsrHypervisorContext.AccountCredits -= fine;
                c.TotalEarnedCredits -= fine;

                int pIdx = (int)c.Path;
                if (pIdx >= 0 && pIdx < MsrHypervisorContext.Reputations.Length)
                    MsrHypervisorContext.Reputations[pIdx].Xp = Math.Max(0, MsrHypervisorContext.Reputations[pIdx].Xp - repLoss);

                string alertMsg = $"LIVE PULL: '{cleanHost}' yanked with {hitCount} live VM(s) (-{fine:N0} Cr, -{repLoss} Rep)";
                MsrContractBillingService.RecordHistory(c, succeeded: false, repDelta: -repLoss, alertMsg);

                if (c.Mode == MsrWorkloadMode.SlaContinuous)
                {
                    float shock = c.StrictZeroThrottle ? 20f : 12f;
                    c.SlaHealth = Math.Max(0f, c.SlaHealth - shock);
                    c.HealthNote = alertMsg;
                }
                else if (c.Mode == MsrWorkloadMode.BatchJob)
                {
                    if (c.BatchForbidInterruptions)
                    {
                        MsrContractBillingService.ApplyContractBreachPenalty(
                            c, 1.0f, $"Corrupted by reckless live-pull of '{cleanHost}'", out _, out _, out _, out _);
                        MsrHypervisorEngine.ReleaseDedicatedFirewallForContract(c);
                        MsrHypervisorContext.ActiveContracts.RemoveAt(ci);
                    }
                    else
                    {
                        c.BatchProgressUnits = c.BatchLastCheckpointUnits;
                        c.BatchRolledBackThisOutage = true;
                        c.HealthNote = alertMsg;
                    }
                }
            }

            if (anyAffected)
            {
                MsrHypervisorContext.TickAccumulator = MsrHypervisorContext.TickIntervalSeconds;
                MsrHypervisorContext.StateRevision++;
                MsrHypervisorContext.RequestImmediateNetworkSync();
            }
        }

        public static int EvacuateGroup(MsrNetworkSnapshot snap, string srcGroup, string destGroup, out string feedback)
        {
            string cleanSrc = MsrServerGroups.SanitizeGroupName(srcGroup);
            string cleanDst = MsrServerGroups.SanitizeGroupName(destGroup);
            if (string.IsNullOrEmpty(cleanSrc) || string.IsNullOrEmpty(cleanDst) ||
                string.Equals(cleanSrc, cleanDst, StringComparison.OrdinalIgnoreCase))
            {
                feedback = "Choose a different destination Group.";
                return 0;
            }

            long scopeId = MsrHypervisorContext.GetNetworkScopeId(snap);
            if (MsrHypervisorContext.GetClusterRole(scopeId, cleanDst) == MsrClusterRole.ResearchLab)
            {
                feedback = $"Evacuation blocked: '{cleanDst}' is dedicated to R&D Lab.";
                return 0;
            }

            int started = 0;
            string lastErr = string.Empty;
            List<MsrActiveContract> list = MsrHypervisorContext.GetContractsForSnapshot(snap);
            for (int i = 0; i < list.Count; i++)
            {
                MsrActiveContract c = list[i];
                if (!string.Equals(c.GroupName, cleanSrc, StringComparison.OrdinalIgnoreCase)) continue;
                if (c.Phase != MsrContractPhase.Running) continue;
                if (StartContractMigration(snap, c.ContractId, cleanDst, out string err))
                    started++;
                else
                    lastErr = err;
            }

            feedback = started > 0
                ? $"Started live migration of {started} contract(s) from '{cleanSrc}' -> '{cleanDst}'."
                : (string.IsNullOrEmpty(lastErr) ? $"No running contracts in '{cleanSrc}' to evacuate." : $"Evacuation blocked: {lastErr}");
            return started;
        }

        public static bool ResolveChangeOrder(MsrNetworkSnapshot snap, int contractId, int expectedOrderId, bool approve, out string feedback)
        {
            MsrActiveContract c = MsrHypervisorContext.FindActiveContract(contractId);
            if (c == null || c.PendingOrder == null)
            {
                feedback = "No pending Change Order on this contract.";
                return false;
            }
            if (expectedOrderId > 0 && c.PendingOrder.OrderId != expectedOrderId)
            {
                feedback = "Change Order already processed.";
                return false;
            }

            MsrChangeOrder ord = c.PendingOrder;
            if (!approve)
            {
                if (ord.IsScaleDown)
                {
                    // Customer always reclaims scale-down capacity when declined or expired
                    ApplyScaleDown(c, ord);
                    feedback = $"Released {Math.Abs(ord.DeltaVms)} VM(s) / {Math.Abs(ord.DeltaExtraStorageTb):F0} TB per customer scale-down.";
                }
                else
                {
                    c.PendingOrder = null;
                    c.NextScalingTimerSec = NextScalingCooldownSec();
                    feedback = $"Declined expansion for '{c.Title}'.";
                }
                MsrHypervisorContext.StateRevision++;
                return true;
            }

            if (ord.IsScaleDown)
            {
                ApplyScaleDown(c, ord);
                MsrHypervisorContext.StateRevision++;
                feedback = $"Approved scale-down on '{c.Title}'.";
                return true;
            }

            if (!MsrGroupAdmissionService.CanApproveChangeOrder(snap, c, out string reason))
            {
                feedback = reason;
                return false;
            }

            ApplyScaleUp(c, ord);
            MsrHypervisorContext.StateRevision++;
            feedback = $"Approved expansion on '{c.Title}' — downloading new capacity over WAN.";
            return true;
        }

        public static void SetAutoApprove(int contractId, bool enabled)
        {
            MsrActiveContract c = MsrHypervisorContext.FindActiveContract(contractId);
            if (c == null) return;
            c.AutoApproveScaling = enabled;
            MsrHypervisorContext.StateRevision++;
        }

        public static bool SetVmHostPin(int contractId, int vmId, long targetHostRefId, bool pinned, out string feedback)
        {
            feedback = string.Empty;
            MsrActiveContract c = MsrHypervisorContext.FindActiveContract(contractId);
            if (c == null)
            {
                feedback = "Contract not found.";
                return false;
            }

            MsrVmInstance targetVm = null;
            for (int i = 0; i < c.Vms.Count; i++)
            {
                if (c.Vms[i].VmId == vmId)
                {
                    targetVm = c.Vms[i];
                    break;
                }
            }
            if (targetVm == null)
            {
                feedback = "VM not found.";
                return false;
            }

            if (!pinned && targetHostRefId == 0L)
            {
                targetVm.IsHostPinned = false;
                if (targetVm.Status == MsrVmStatus.Offline)
                {
                    targetVm.HostComputeRefId = 0L;
                    targetVm.HostComputeName = string.Empty;
                    targetVm.HostRackName = string.Empty;
                    targetVm.IsMaintenanceParked = false;
                    targetVm.StatusNote = "Unpinned — scheduling onto healthy host...";
                }
                feedback = $"Unpinned {targetVm.Name} (auto-placement enabled).";
            }
            else if (targetHostRefId != 0L)
            {
                targetVm.HostComputeRefId = targetHostRefId;
                targetVm.IsHostPinned = pinned;
                targetVm.IsMaintenanceParked = false;
                if (targetVm.Status == MsrVmStatus.Offline)
                    targetVm.StatusNote = "Migrating to target host...";
                feedback = pinned
                    ? $"Pinned {targetVm.Name} to host #{targetHostRefId}."
                    : $"Live-migrated {targetVm.Name} to host #{targetHostRefId} (unpinned).";
            }
            else
            {
                feedback = "No target host specified.";
                return false;
            }

            MsrHypervisorContext.TickAccumulator = MsrHypervisorContext.TickIntervalSeconds;
            MsrHypervisorContext.StateRevision++;
            MsrHypervisorContext.RequestImmediateNetworkSync();
            return true;
        }

        /// <summary>
        /// Clears <see cref="MsrVmInstance.IsHostPinned"/> on all pinned Customer VMs currently bound to
        /// <paramref name="hostRefId"/>. Any offline pinned VM also clears its stale host reference so the
        /// scheduler immediately recovers it onto an active peer host.
        /// </summary>
        public static int UnpinHostVms(long hostRefId, out string feedback)
        {
            if (hostRefId == 0L)
            {
                feedback = "Invalid host.";
                return 0;
            }

            int unpinned = 0;
            for (int ci = 0; ci < MsrHypervisorContext.ActiveContracts.Count; ci++)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[ci];
                for (int vi = 0; vi < c.Vms.Count; vi++)
                {
                    MsrVmInstance vm = c.Vms[vi];
                    if (vm.HostComputeRefId == hostRefId && vm.IsHostPinned)
                    {
                        vm.IsHostPinned = false;
                        if (vm.Status == MsrVmStatus.Offline)
                        {
                            vm.HostComputeRefId = 0L;
                            vm.HostComputeName = string.Empty;
                            vm.HostRackName = string.Empty;
                            vm.IsMaintenanceParked = false;
                            vm.StatusNote = "Unpinned — scheduling onto healthy host...";
                        }
                        unpinned++;
                    }
                }
            }

            if (unpinned > 0)
            {
                MsrHypervisorContext.TickAccumulator = MsrHypervisorContext.TickIntervalSeconds;
                MsrHypervisorContext.StateRevision++;
                MsrHypervisorContext.RequestImmediateNetworkSync();
                feedback = $"Unpinned {unpinned} VM(s) on host.";
            }
            else
            {
                feedback = "No pinned VMs on this host.";
            }
            return unpinned;
        }

        private struct HostMigratePeer
        {
            public long HostRefId;
            public int FreeCpu;
            public int FreeRam;
            public int FreeGpu;
            public int FreeVram;
            public bool HasGpuHardware;
            public float AvgCpuClockGhz;
            public float AvgGpuClockGhz;
            public float HostDelayMs;
            public MsrHostAffinityRole AffinityRole;
        }

        private struct HostMigrateCandidate
        {
            public MsrVmInstance Vm;
            public MsrActiveContract Contract;
            public float Weight;
        }

        /// <summary>
        /// Pure read-only dry-run showing how many Customer VMs on <paramref name="sourceHostRefId"/>
        /// can live-migrate right now onto peer Active hosts in the same cluster (or onto a specific
        /// <paramref name="targetHostRefId"/> when non-zero) without entering Maintenance Mode.
        /// </summary>
        public static void SimulateMigrateHostVmsPreview(
            MsrNetworkSnapshot snap,
            long sourceHostRefId,
            long targetHostRefId,
            bool includePinned,
            out int movableCount,
            out int fittingCount,
            out int pinnedSkippedCount,
            out int blockedNoRoomCount)
        {
            movableCount = 0;
            fittingCount = 0;
            pinnedSkippedCount = 0;
            blockedNoRoomCount = 0;
            if (snap == null || sourceHostRefId == 0L) return;

            ExecuteOrSimulateHostVmMigration(
                snap, sourceHostRefId, targetHostRefId, includePinned, pinOnTarget: false, commit: false,
                out movableCount, out fittingCount, out pinnedSkippedCount, out blockedNoRoomCount, out _);
        }

        /// <summary>
        /// Live-migrates Customer VMs off <paramref name="sourceHostRefId"/> onto healthy Active peer hosts
        /// in the same cluster (auto-distributing when <paramref name="targetHostRefId"/> is 0, or targeting
        /// a specific peer host when non-zero) WITHOUT locking the source host into Maintenance Mode.
        /// Any VM that cannot fit onto peers remains running safely on the source host (zero downtime).
        /// </summary>
        public static int MigrateHostVms(
            MsrNetworkSnapshot snap,
            long sourceHostRefId,
            long targetHostRefId,
            bool includePinned,
            bool pinOnTarget,
            out int skippedCount,
            out string feedback)
        {
            skippedCount = 0;
            if (snap == null || sourceHostRefId == 0L)
            {
                feedback = "Invalid source host.";
                return 0;
            }

            ExecuteOrSimulateHostVmMigration(
                snap, sourceHostRefId, targetHostRefId, includePinned, pinOnTarget, commit: true,
                out _, out int migrated, out int pinnedSkipped, out int blockedNoRoom, out feedback);
            skippedCount = pinnedSkipped + blockedNoRoom;
            return migrated;
        }

        private static void ExecuteOrSimulateHostVmMigration(
            MsrNetworkSnapshot snap,
            long sourceHostRefId,
            long targetHostRefId,
            bool includePinned,
            bool pinOnTarget,
            bool commit,
            out int movableCount,
            out int fittingCount,
            out int pinnedSkippedCount,
            out int blockedNoRoomCount,
            out string feedback)
        {
            movableCount = 0;
            fittingCount = 0;
            pinnedSkippedCount = 0;
            blockedNoRoomCount = 0;
            feedback = string.Empty;

            // Locate source compute unit and its owning cluster
            MsrGroupSnapshot srcGroup = null;
            string srcHostName = $"Host #{sourceHostRefId}";
            for (int gi = 0; gi < snap.Groups.Count && srcGroup == null; gi++)
            {
                MsrGroupSnapshot g = snap.Groups[gi];
                for (int mi = 0; mi < g.Members.Count; mi++)
                {
                    MsrUnitSnapshot u = g.Members[mi].Unit;
                    if (u != null && u.IsCompute && u.ReferenceId == sourceHostRefId)
                    {
                        srcGroup = g;
                        srcHostName = u.DisplayName;
                        break;
                    }
                }
            }

            if (srcGroup == null)
            {
                feedback = "Source host is not assigned to a cluster.";
                return;
            }

            long scopeId = MsrHypervisorContext.GetNetworkScopeId(snap);
            int ovc = MsrHypervisorContext.GetGroupOvercommitRatio(scopeId, srcGroup.GroupName);

            // Collect eligible healthy Active peer compute hosts in the same cluster
            var peers = new List<HostMigratePeer>(8);
            var peerIndexByRef = new Dictionary<long, int>(8);
            for (int mi = 0; mi < srcGroup.Members.Count; mi++)
            {
                MsrGroupMemberSnapshot m = srcGroup.Members[mi];
                MsrUnitSnapshot u = m.Unit;
                if (u == null || !u.IsCompute || u.ReferenceId == sourceHostRefId) continue;
                if (targetHostRefId != 0L && u.ReferenceId != targetHostRefId) continue;
                bool active = m.Rack != null && m.Rack.IsOnline && !m.Rack.IsHalted && !u.IsDraining && !u.IsInMaintenance;
                if (!active) continue;

                peerIndexByRef[u.ReferenceId] = peers.Count;
                peers.Add(new HostMigratePeer
                {
                    HostRefId = u.ReferenceId,
                    FreeCpu = u.Specs.CpuCores * ovc,
                    FreeRam = u.Specs.RamGb,
                    FreeGpu = u.Specs.GpuCores * ovc,
                    FreeVram = u.Specs.GpuVramGb,
                    HasGpuHardware = u.Specs.GpuCores > 0,
                    AvgCpuClockGhz = u.Specs.AvgCpuClockGhz,
                    AvgGpuClockGhz = u.Specs.AvgGpuClockGhz,
                    HostDelayMs = Math.Max(u.HostCpuDelayMs, u.HostGpuDelayMs),
                    AffinityRole = u.AffinityRole
                });
            }

            // Deduct existing live VM reservations on each peer AND collect source host VMs
            var candidates = new List<HostMigrateCandidate>(16);
            for (int ci = 0; ci < MsrHypervisorContext.ActiveContracts.Count; ci++)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[ci];
                for (int vi = 0; vi < c.Vms.Count; vi++)
                {
                    MsrVmInstance vm = c.Vms[vi];
                    if (vm.Status == MsrVmStatus.ShuttingDown || vm.IsDownloadingExpansion || vm.IsMaintenanceParked)
                        continue;

                    if (vm.HostComputeRefId == sourceHostRefId)
                    {
                        if (vm.IsHostPinned && !includePinned)
                        {
                            pinnedSkippedCount++;
                            continue;
                        }
                        movableCount++;
                        float w = vm.GpuCores * 1000f + vm.GpuVramGb * 25f + vm.RamGb * 4f + vm.CpuCores;
                        candidates.Add(new HostMigrateCandidate { Vm = vm, Contract = c, Weight = w });
                    }
                    else if (vm.HostComputeRefId != 0L && peerIndexByRef.TryGetValue(vm.HostComputeRefId, out int pIdx))
                    {
                        HostMigratePeer p = peers[pIdx];
                        p.FreeCpu -= vm.CpuCores;
                        p.FreeRam -= vm.RamGb;
                        p.FreeGpu -= vm.GpuCores;
                        p.FreeVram -= vm.GpuVramGb;
                        peers[pIdx] = p;
                    }
                }
            }

            if (movableCount == 0)
            {
                feedback = pinnedSkippedCount > 0
                    ? $"No unpinned VMs on '{srcHostName}' ({pinnedSkippedCount} pinned VM(s) excluded)."
                    : $"No active Customer VMs hosted on '{srcHostName}'.";
                return;
            }

            if (peers.Count == 0)
            {
                blockedNoRoomCount = movableCount;
                feedback = targetHostRefId != 0L
                    ? "Target peer host is offline, draining, or in Maintenance Mode."
                    : $"No other active Compute peer hosts available in '{srcGroup.GroupName}'.";
                return;
            }

            // Largest-first packing so heavy GPU/RAM VMs claim fitting peers first
            candidates.Sort((a, b) => b.Weight.CompareTo(a.Weight));

            for (int i = 0; i < candidates.Count; i++)
            {
                HostMigrateCandidate cand = candidates[i];
                MsrVmInstance vm = cand.Vm;
                MsrHostAffinityRole vmRole = MsrHostAffinityHelper.ClassifyVmAffinity(
                    MsrContractGenerator.GetEffectiveVmClass(vm.Name, vm.GpuCores),
                    cand.Contract != null ? cand.Contract.Archetype : MsrWorkloadArchetype.InteractiveBurst);

                int bestPeerIdx = -1;
                float bestScore = float.NegativeInfinity;
                for (int p = 0; p < peers.Count; p++)
                {
                    HostMigratePeer peer = peers[p];
                    if (peer.FreeCpu < vm.CpuCores || peer.FreeRam < vm.RamGb ||
                        peer.FreeGpu < vm.GpuCores || peer.FreeVram < vm.GpuVramGb)
                        continue;

                    float gpuPenalty = (vm.GpuCores == 0 && peer.HasGpuHardware) ? -500f : 0f;
                    float affBonus = MsrHostAffinityHelper.ComputeAffinityScoreDelta(peer.AffinityRole, vmRole) * 8f;
                    int vmTier = cand.Contract != null ? cand.Contract.Tier : 0;
                    float clockDelta = MsrVmPlacementScheduler.ComputeClockTierScoreDelta(
                        vmTier, vm.GpuCores > 0, peer.AvgCpuClockGhz, peer.AvgGpuClockGhz) * 2f;
                    float sc = peer.FreeRam * 2f + peer.FreeCpu + affBonus + gpuPenalty + clockDelta - peer.HostDelayMs * 4f;
                    if (sc > bestScore)
                    {
                        bestScore = sc;
                        bestPeerIdx = p;
                    }
                }

                if (bestPeerIdx >= 0)
                {
                    HostMigratePeer chosen = peers[bestPeerIdx];
                    chosen.FreeCpu -= vm.CpuCores;
                    chosen.FreeRam -= vm.RamGb;
                    chosen.FreeGpu -= vm.GpuCores;
                    chosen.FreeVram -= vm.GpuVramGb;
                    peers[bestPeerIdx] = chosen;
                    fittingCount++;

                    if (commit)
                    {
                        vm.HostComputeRefId = chosen.HostRefId;
                        vm.IsHostPinned = pinOnTarget;
                        vm.IsMaintenanceParked = false;
                        if (vm.Status == MsrVmStatus.Offline)
                            vm.Status = MsrVmStatus.Running;
                        vm.StatusNote = pinOnTarget ? "Live-migrated & pinned" : "Live-migrated off host";
                    }
                }
                else
                {
                    blockedNoRoomCount++;
                }
            }

            if (commit && fittingCount > 0)
            {
                MsrHypervisorContext.TickAccumulator = MsrHypervisorContext.TickIntervalSeconds;
                MsrHypervisorContext.StateRevision++;
                MsrHypervisorContext.RequestImmediateNetworkSync();
            }

            if (fittingCount > 0 && blockedNoRoomCount == 0)
            {
                feedback = $"Live-migrated {fittingCount} VM(s) off '{srcHostName}'" +
                           (pinnedSkippedCount > 0 ? $" ({pinnedSkippedCount} pinned kept)" : string.Empty) + ".";
            }
            else if (fittingCount > 0)
            {
                feedback = $"Live-migrated {fittingCount}/{movableCount} VM(s) off '{srcHostName}' ({blockedNoRoomCount} stayed: peers lack 1:1 RAM/VRAM or vCPU).";
            }
            else
            {
                feedback = $"Could not migrate VMs off '{srcHostName}' — peer host(s) lack free 1:1 RAM/VRAM or vCPU headroom.";
            }
        }

        public static bool ResolveContractRenewal(int contractId, bool renew, out string feedback)
        {
            MsrActiveContract c = MsrHypervisorContext.FindActiveContract(contractId);
            if (c == null || c.Mode != MsrWorkloadMode.SlaContinuous)
            {
                feedback = "Contract not found.";
                return false;
            }
            if (c.Phase == MsrContractPhase.Terminating)
            {
                feedback = "Contract is already offboarding.";
                return false;
            }
            if (c.RenewalState == MsrRenewalState.None)
            {
                feedback = "Contract is not yet in its final renewal window.";
                return false;
            }

            c.RenewalState = renew ? MsrRenewalState.WillRenew : MsrRenewalState.WillExpire;
            MsrHypervisorContext.StateRevision++;
            MsrHypervisorContext.RequestImmediateNetworkSync();
            feedback = renew
                ? $"'{c.Title}' will roll seamlessly into a new {c.RenewalProposedTermDays}d term @ {c.RenewalProposedMarketMult:F2}x at maturity."
                : $"'{c.Title}' will mature cleanly at 0.0d with 0 penalty and release cluster/VLAN resources.";
            return true;
        }

        public static bool CancelContract(int contractId, out string feedback, bool forceImmediate = false)
        {
            for (int i = 0; i < MsrHypervisorContext.ActiveContracts.Count; i++)
            {
                if (MsrHypervisorContext.ActiveContracts[i].ContractId == contractId)
                {
                    MsrActiveContract c = MsrHypervisorContext.ActiveContracts[i];

                    // Route Commissioning Qualification Trials abort cleanly with zero Credit/Rep penalty so players can retry anytime
                    if (c.IsClearanceTrial)
                    {
                        c.VolumeExtents.Clear();
                        c.MigrationDestExtents.Clear();
                        MsrHypervisorEngine.ReleaseDedicatedFirewallForContract(c);
                        MsrHypervisorContext.ActiveContracts.RemoveAt(i);
                        MsrContractBillingService.RecordHistory(c, succeeded: false, repDelta: 0, "Qualification Trial aborted (retry anytime)");
                        MsrHypervisorContext.StateRevision++;
                        feedback = $"Aborted Qualification Trial '{c.Title}' — no penalty (retry anytime from Trading -> Route Commissioning).";
                        return true;
                    }

                    // Breaking an active fixed-term SLA contract early applies a scaled buyout fee upfront
                    // then enters the 2-stage Notice Period -> WAN Export offboard workflow.
                    bool needsOffboard = !forceImmediate &&
                                         c.Mode == MsrWorkloadMode.SlaContinuous &&
                                         (c.Phase == MsrContractPhase.Running || c.Phase == MsrContractPhase.Migrating);
                    if (needsOffboard)
                    {
                        string buyoutNote = string.Empty;
                        if (!c.EarlyBreakPenaltyApplied && c.ContractTermSeconds > 1f)
                        {
                            MsrContractBillingService.ApplyEarlyTerminationBuyout(
                                c, out int buyoutCr, out int repLost, out int oldRank, out int newRank);
                            string rankTag = newRank < oldRank ? $" (Rank {oldRank}->{newRank})" : string.Empty;
                            buyoutNote = $" Early break fee: -{buyoutCr:N0} Cr, -{repLost} Rep{rankTag}.";
                        }

                        float offboardGb = c.ComputeOffboardPayloadGb();
                        float noticeSec = MsrHypervisorContext.ComputeOffboardNoticeSeconds(c.Tier);
                        c.Phase = MsrContractPhase.Terminating;
                        c.PendingOrder = null;
                        c.MigratingToGroup = string.Empty;
                        c.MigratingToScopeId = 0L;
                        c.MigratingToVlanId = 1;
                        c.MigrationTotalGb = 0f;
                        c.MigrationDoneGb = 0f;
                        c.MigrationDestExtents.Clear();
                        c.OffboardNoticeTotalSec = noticeSec;
                        c.OffboardNoticeRemainingSec = noticeSec;
                        c.TransferTotalGb = offboardGb;
                        c.TransferDoneGb = 0f;
                        c.LastTransferRateGBps = 0f;
                        c.TransferBottleneck = "Waiting for notice period...";
                        c.BatchDeadlineRemainingSec = Mathf.Clamp(offboardGb * 12f + 120f, 180f, 480f);
                        c.NextScalingTimerSec = Math.Max(1, c.Vms.Count); // stores initial VM count for staggered shutdown!
                        int noticeMin = Mathf.RoundToInt(noticeSec / 60f);
                        c.HealthNote = $"Notice period ({noticeMin}m) — VMs remain live & SLA active until WAN export begins";
                        MsrHypervisorContext.StateRevision++;
                        feedback = $"Served {noticeMin}m notice on '{c.Title}'.{buyoutNote} Keep SLA >= 80% during export.";
                        return true;
                    }

                    c.VolumeExtents.Clear();
                    c.MigrationDestExtents.Clear();
                    MsrHypervisorEngine.ReleaseDedicatedFirewallForContract(c);
                    MsrHypervisorContext.ActiveContracts.RemoveAt(i);

                    bool forcedActiveSla = c.Phase == MsrContractPhase.Terminating ||
                                           (forceImmediate && c.Mode == MsrWorkloadMode.SlaContinuous &&
                                            (c.Phase == MsrContractPhase.Running || c.Phase == MsrContractPhase.Migrating));
                    bool abandonedBatch = c.Mode == MsrWorkloadMode.BatchJob &&
                                          (c.Phase == MsrContractPhase.Running ||
                                           c.Phase == MsrContractPhase.Migrating ||
                                           c.Phase == MsrContractPhase.Uploading);

                    if (forcedActiveSla || abandonedBatch)
                    {
                        float scale = (forcedActiveSla && c.EarlyBreakPenaltyApplied) ? 0.50f : 1.0f;
                        string reason = forcedActiveSla
                            ? (c.EarlyBreakPenaltyApplied ? "Force-cut during early-break offboard" : "Force-cut before customer offboard completed")
                            : "Batch job abandoned by operator";
                        MsrContractBillingService.ApplyContractBreachPenalty(
                            c, scale, reason, out int fine, out int repLost, out int oldRank, out int newRank);
                        MsrHypervisorContext.StateRevision++;
                        string rankTag = newRank < oldRank ? $" · Rank {oldRank}->{newRank}!" : string.Empty;
                        feedback = $"{(forcedActiveSla ? "Force-cut" : "Abandoned")} '{c.Title}' — Fine -{fine:N0} Cr, -{repLost} Rep{rankTag}";
                        return true;
                    }

                    if (c.Phase == MsrContractPhase.Downloading && c.AgeSeconds >= MsrHypervisorEngine.DownloadFreeCancelGraceSec)
                    {
                        MsrContractBillingService.ApplyContractBreachPenalty(
                            c, 0.25f, "Cancelled mid-download", out int fine, out int repLost, out int oldRank, out int newRank);
                        MsrHypervisorContext.StateRevision++;
                        string rankTag = newRank < oldRank ? $" · Rank {oldRank}->{newRank}!" : string.Empty;
                        feedback = $"Cancelled '{c.Title}' mid-download — Fee -{fine:N0} Cr, -{repLost} Rep{rankTag}";
                        return true;
                    }

                    MsrContractBillingService.RecordHistory(c, succeeded: false, repDelta: 0, "Cancelled during grace window (0 Cr fine)");
                    MsrHypervisorContext.StateRevision++;
                    feedback = $"Cancelled '{c.Title}' within grace window (0 Cr fine).";
                    return true;
                }
            }
            feedback = "Contract not found.";
            return false;
        }

        /// <summary>
        /// Idempotently withdraws up to requestedAmount from AccountCredits onto one or more
        /// vanilla Stationeers CreditCards (capped at CreditCard.MAX_CURRENCY = 100,000 Cr per card).
        /// Deduplicated by txId so echoed MotherboardCommand RPCs in multiplayer never double-pay!
        /// </summary>
        public static bool ExecuteCardPayout(
            int txId, long requestedAmount, long[] cardRefIds, out long totalPaid, out int cardsCredited, out string feedback)
        {
            totalPaid = 0L;
            cardsCredited = 0;
            feedback = string.Empty;

            if (txId != 0 && !MsrHypervisorContext.ProcessedPayoutTxIds.Add(txId))
                return false; // Already applied (e.g. multiplayer RPC echo)

            if (MsrHypervisorContext.AccountCredits < 0L)
            {
                feedback = $"Account has {-MsrHypervisorContext.AccountCredits:N0} Cr in SLA breach debt — earn Credits to clear debt before withdrawing.";
                return false;
            }
            if (MsrHypervisorContext.AccountCredits == 0L)
            {
                feedback = "No Datacenter Account Credits available to withdraw.";
                return false;
            }
            if (requestedAmount <= 0L || cardRefIds == null || cardRefIds.Length == 0)
            {
                feedback = "No target Credit Card selected.";
                return false;
            }

            long remaining = Math.Min(requestedAmount, MsrHypervisorContext.AccountCredits);
            var usedCardIds = new HashSet<long>();

            for (int i = 0; i < cardRefIds.Length && remaining > 0L && MsrHypervisorContext.AccountCredits > 0L; i++)
            {
                long id = cardRefIds[i];
                if (id == 0L || !usedCardIds.Add(id)) continue;
                if (!Thing.TryFind(id, out Thing thing) || !(thing is CreditCard card) || card.IsBeingDestroyed)
                    continue;

                int room = Mathf.Max(0, CreditCard.MAX_CURRENCY - Mathf.CeilToInt(card.Currency - 0.001f));
                if (room <= 0) continue;

                long transfer = Math.Min(remaining, Math.Min(MsrHypervisorContext.AccountCredits, (long)room));
                if (transfer <= 0L) continue;

                MsrHypervisorContext.AccountCredits -= transfer;
                card.Currency = Mathf.Min(CreditCard.MAX_CURRENCY, card.Currency + transfer);
                remaining -= transfer;
                totalPaid += transfer;
                cardsCredited++;
            }

            if (totalPaid > 0L)
            {
                MsrHypervisorContext.StateRevision++;
                feedback = cardsCredited == 1
                    ? $"Paid out {totalPaid:N0} Cr to Credit Card."
                    : $"Paid out {totalPaid:N0} Cr across {cardsCredited} Credit Cards.";
                return true;
            }

            feedback = "Selected Credit Card(s) are already at the 100,000 Cr cap.";
            return false;
        }

        /// <summary>
        /// Idempotently deposits up to requestedAmount from one or more carried vanilla Stationeers
        /// CreditCards into Datacenter AccountCredits. Deduplicated by txId so echoed MotherboardCommand
        /// RPCs in multiplayer never double-credit!
        /// </summary>
        public static bool ExecuteCardDeposit(
            int txId, long requestedAmount, long[] cardRefIds, out long totalDeposited, out int cardsDebited, out string feedback)
        {
            totalDeposited = 0L;
            cardsDebited = 0;
            feedback = string.Empty;

            if (txId != 0 && !MsrHypervisorContext.ProcessedPayoutTxIds.Add(txId))
                return false; // Already applied (e.g. multiplayer RPC echo)

            if (requestedAmount <= 0L || cardRefIds == null || cardRefIds.Length == 0)
            {
                feedback = "No source Credit Card selected.";
                return false;
            }

            long remaining = requestedAmount;
            var usedCardIds = new HashSet<long>();

            for (int i = 0; i < cardRefIds.Length && remaining > 0L; i++)
            {
                long id = cardRefIds[i];
                if (id == 0L || !usedCardIds.Add(id)) continue;
                if (!Thing.TryFind(id, out Thing thing) || !(thing is CreditCard card) || card.IsBeingDestroyed)
                    continue;

                int bal = Math.Max(0, Mathf.FloorToInt(card.Currency + 0.001f));
                if (bal <= 0) continue;

                long transfer = Math.Min(remaining, (long)bal);
                if (transfer <= 0L) continue;

                card.Currency = Mathf.Max(0f, card.Currency - transfer);
                MsrHypervisorContext.AccountCredits += transfer;
                remaining -= transfer;
                totalDeposited += transfer;
                cardsDebited++;
            }

            if (totalDeposited > 0L)
            {
                MsrHypervisorContext.StateRevision++;
                feedback = cardsDebited == 1
                    ? $"Deposited {totalDeposited:N0} Cr from Credit Card into Datacenter Treasury."
                    : $"Deposited {totalDeposited:N0} Cr across {cardsDebited} Credit Cards into Datacenter Treasury.";
                return true;
            }

            feedback = "Selected Credit Card(s) have no Credits to deposit.";
            return false;
        }

        /// <summary>
        /// Idempotently pays off outstanding negative AccountCredits (SLA breach debt) IN FULL from one or more
        /// carried vanilla Stationeers CreditCards. Atomic: validates that total balance covers full debt before
        /// deducting a single credit, and deduplicates by txId so multiplayer RPC echoes never double-charge!
        /// </summary>
        public static bool ExecuteCardDebtPayment(
            int txId, long[] cardRefIds, out long totalPaid, out int cardsDebited, out string feedback)
        {
            totalPaid = 0L;
            cardsDebited = 0;
            feedback = string.Empty;

            if (txId != 0 && !MsrHypervisorContext.ProcessedPayoutTxIds.Add(txId))
                return false; // Already applied (e.g. multiplayer RPC echo)

            if (MsrHypervisorContext.AccountCredits >= 0L)
            {
                feedback = "No SLA breach debt to pay.";
                return false;
            }
            if (cardRefIds == null || cardRefIds.Length == 0)
            {
                feedback = "No Credit Card selected.";
                return false;
            }

            long debtOwed = -MsrHypervisorContext.AccountCredits;
            var validCards = new List<CreditCard>(cardRefIds.Length);
            var seenIds = new HashSet<long>();
            long totalAvailable = 0L;

            // Pass 1: Verify server-authoritative balances cover full debt before touching any card
            for (int i = 0; i < cardRefIds.Length; i++)
            {
                long id = cardRefIds[i];
                if (id == 0L || !seenIds.Add(id)) continue;
                if (!Thing.TryFind(id, out Thing thing) || !(thing is CreditCard card) || card.IsBeingDestroyed)
                    continue;

                int bal = Math.Max(0, Mathf.FloorToInt(card.Currency + 0.001f));
                if (bal <= 0) continue;
                validCards.Add(card);
                totalAvailable += bal;
            }

            if (totalAvailable < debtOwed)
            {
                feedback = $"Insufficient balance on Credit Card(s): {totalAvailable:N0} / {debtOwed:N0} Cr needed to pay debt in full.";
                return false;
            }

            // Pass 2: Deduct exact debtOwed across the validated cards and zero out AccountCredits
            long remaining = debtOwed;
            for (int i = 0; i < validCards.Count && remaining > 0L; i++)
            {
                CreditCard card = validCards[i];
                int bal = Math.Max(0, Mathf.FloorToInt(card.Currency + 0.001f));
                long take = Math.Min(remaining, (long)bal);
                if (take <= 0L) continue;

                card.Currency = Mathf.Max(0f, card.Currency - take);
                remaining -= take;
                totalPaid += take;
                cardsDebited++;
            }

            MsrHypervisorContext.AccountCredits += totalPaid;
            MsrHypervisorContext.StateRevision++;
            feedback = cardsDebited == 1
                ? $"Paid {totalPaid:N0} Cr SLA debt in full from Credit Card."
                : $"Paid {totalPaid:N0} Cr SLA debt in full across {cardsDebited} Credit Cards.";
            return true;
        }

        public static void ApplyScaleUp(MsrActiveContract c, MsrChangeOrder ord)
        {
            int addVms = Math.Max(0, ord.DeltaVms);
            float dlPerVm = Math.Max(1f, c.ExpansionVmDownloadGb);
            for (int i = 0; i < addVms; i++)
                c.Vms.Add(CreateVmFromTemplate(c, MsrVmStatus.Downloading, downloadGb: dlPerVm));

            if (ord.DeltaExtraStorageTb > 0.01f)
            {
                float prevExtra = c.CurrentExtraStorageTb;
                c.CurrentExtraStorageTb = Mathf.Min(c.MaxExtraStorageTb, c.CurrentExtraStorageTb + ord.DeltaExtraStorageTb);
                MsrLivingVmSim.OnExtraStorageChanged(c, prevExtra);
                // Online ZVOL quota expansion grows LiveExtraStorageTb smoothly without taking live VMs offline
                // or risking resurrecting a ShuttingDown VM from a prior Scale-Down.
            }

            c.CurrentPayoutPerCycle = Math.Max(5, c.CurrentPayoutPerCycle + ord.DeltaPayoutPerCycle);
            c.PendingOrder = null;
            c.NextScalingTimerSec = NextScalingCooldownSec();
        }

        public static void ApplyScaleDown(MsrActiveContract c, MsrChangeOrder ord)
        {
            int removeVms = Math.Max(0, -ord.DeltaVms);
            int activeLeft = c.ActiveVmCount;
            int marked = 0;

            MsrContractGenerator.GetTopologyRoles(c.Path, c.Title, out _, out string[] scaleRoles);
            var scaleRoleSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (scaleRoles != null)
            {
                for (int r = 0; r < scaleRoles.Length; r++)
                    scaleRoleSet.Add(scaleRoles[r]);
            }

            // Pass 0: drain scale-role worker replicas first (preserves core lb/auth/db/ctrl nodes!)
            // Pass 1: drain any non-Control nodes next; Pass 2: fallback to any remaining node above MinVms.
            for (int pass = 0; pass < 3 && marked < removeVms && activeLeft > c.MinVms; pass++)
            {
                for (int i = c.Vms.Count - 1; i >= 0 && marked < removeVms && activeLeft > c.MinVms; i--)
                {
                    MsrVmInstance vm = c.Vms[i];
                    if (vm.Status == MsrVmStatus.ShuttingDown) continue;

                    string role = MsrContractGenerator.ExtractRoleFromVmName(vm.Name);
                    MsrVmClass cls = MsrContractGenerator.GetEffectiveVmClass(vm.Name, vm.GpuCores);
                    if (pass == 0 && !scaleRoleSet.Contains(role)) continue;
                    if (pass == 1 && cls == MsrVmClass.Control) continue;

                    vm.Status = MsrVmStatus.ShuttingDown;
                    vm.LifecycleProgress = 0f;
                    vm.LifecycleDurationSec = 3.5f + marked * 1.2f;
                    vm.StatusNote = "Draining sessions 0%";
                    marked++;
                    activeLeft--;
                }
            }

            if (ord.DeltaExtraStorageTb < -0.01f)
            {
                float prevExtra = c.CurrentExtraStorageTb;
                c.CurrentExtraStorageTb = Mathf.Max(c.MinExtraStorageTb, c.CurrentExtraStorageTb + ord.DeltaExtraStorageTb);
                MsrLivingVmSim.OnExtraStorageChanged(c, prevExtra);
            }

            c.CurrentPayoutPerCycle = Math.Max(5, c.CurrentPayoutPerCycle + ord.DeltaPayoutPerCycle);
            c.PendingOrder = null;
            c.NextScalingTimerSec = NextScalingCooldownSec();
        }

        public static float NextScalingCooldownSec()
        {
            // Slower Stationeers-paced cadence: 8-15 minutes between client scaling orders
            return 480f + MsrHypervisorContext.Rng.Next(420);
        }

        public static MsrVmInstance CreateVmFromTemplate(MsrActiveContract c, MsrVmStatus initialStatus, float downloadGb)
        {
            int slotIndex = Math.Max(0, c.NextVmSequence - 1);
            string vmName = MsrContractGenerator.NextTopologyVmName(c);
            string role = MsrContractGenerator.ExtractRoleFromVmName(vmName);
            MsrVmSpec spec = MsrContractGenerator.ComputeVmSpecForActiveSlot(c, slotIndex, role);
            var vm = new MsrVmInstance
            {
                VmId = MsrHypervisorContext.NextVmId++,
                Name = vmName,
                CpuCores = spec.CpuCores,
                RamGb = spec.RamGb,
                GpuCores = spec.GpuCores,
                GpuVramGb = spec.GpuVramGb,
                StorageTb = spec.StorageTb,
                StorageIoGbps = spec.StorageIoGbps,
                WanGbps = spec.WanGbps,
                Status = initialStatus,
                StatusNote = initialStatus == MsrVmStatus.Downloading ? "Downloading image" : string.Empty,
                DownloadTotalGb = downloadGb,
                DownloadDoneGb = 0f
            };
            if (initialStatus != MsrVmStatus.Downloading)
                MsrLivingVmSim.InitSpawnedVmStorage(c, vm);
            return vm;
        }

        public static bool TryCheckSsdHotPullSanFull(MsrRack12U rack, string clusterName, int ssdTier, int replacementSsdTier = 0)
            => TryCheckSsdHotPullSanFull(null, -1, rack, clusterName, ssdTier, replacementSsdTier);

        public static bool TryCheckSsdHotPullSanFull(
            MsrStorageServer srv,
            int bayIdx,
            MsrRack12U rack,
            string clusterName,
            int ssdTier,
            int replacementSsdTier = 0)
        {
            // 1. Per-server array check: evaluate exact projected UsableTb on THIS Storage Server vs its hosted LiveUsedTb!
            if (srv != null && bayIdx >= 0 && bayIdx < 8)
            {
                MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(srv.ReferenceId);
                if (arr != null)
                {
                    if (arr.LiveUsedTb <= 0.01f)
                        return false; // Empty 0-vol server: pulling an SSD never causes SAN FULL

                    byte t0 = 0, t1 = 0, t2 = 0, t3 = 0, t4 = 0, t5 = 0, t6 = 0, t7 = 0;
                    bool h0 = false, h1 = false, h2 = false, h3 = false, h4 = false, h5 = false, h6 = false, h7 = false;
                    if (srv.Slots != null)
                    {
                        int cnt = Math.Min(srv.Slots.Count, MsrStorageServer.DriveBayCount);
                        for (int b = 0; b < cnt; b++)
                        {
                            byte bt = 0;
                            bool bh = false;
                            if (b == bayIdx)
                            {
                                if (replacementSsdTier > 0)
                                {
                                    bt = (byte)Mathf.Clamp(replacementSsdTier, 1, 4);
                                    bh = true;
                                }
                            }
                            else if (srv.Slots[b]?.Get() is MsrComponentItem d && d.Kind == MsrComponentKind.Drive)
                            {
                                bt = (byte)Mathf.Clamp(d.Tier, 1, 4);
                                bh = !d.IsDriveFailed;
                            }
                            switch (b)
                            {
                                case 0: t0 = bt; h0 = bh; break;
                                case 1: t1 = bt; h1 = bh; break;
                                case 2: t2 = bt; h2 = bh; break;
                                case 3: t3 = bt; h3 = bh; break;
                                case 4: t4 = bt; h4 = bh; break;
                                case 5: t5 = bt; h5 = bh; break;
                                case 6: t6 = bt; h6 = bh; break;
                                case 7: t7 = bt; h7 = bh; break;
                            }
                        }
                    }

                    MsrStorageUnitArrayMirror mir = srv.ArrayMirror;
                    MsrStorageArrayMath.ComputeCapacityFromMirror(
                        in mir,
                        t0, t1, t2, t3, t4, t5, t6, t7,
                        h0, h1, h2, h3, h4, h5, h6, h7,
                        out float projUsableTb, out _, out MsrArrayHealth projHealth, out _, out _);
                    return projHealth != MsrArrayHealth.Offline && projUsableTb < (arr.LiveUsedTb - 0.01f);
                }
            }

            string cleanCluster = MsrServerGroups.SanitizeGroupName(clusterName);
            if (rack == null || string.IsNullOrEmpty(cleanCluster) || ssdTier <= 0) return false;
            float removeTb = MsrHardwareSpecs.GetDrive(ssdTier).CapacityTb;
            float replaceTb = replacementSsdTier > 0 ? MsrHardwareSpecs.GetDrive(replacementSsdTier).CapacityTb : 0f;
            float netRemoveTb = removeTb - replaceTb;
            if (netRemoveTb <= 0.01f) return false;

            CableNetwork net = rack.DataCableNetwork;
            long scopeId = MsrHypervisorContext.GetNetworkScopeId(net, rack);
            float onlineSanTb = 0f;
            foreach (MsrRack12U r in MsrRack12U.ActiveRacks)
            {
                if (r == null || r.IsBeingDestroyed || r.IsCursor) continue;
                bool sameNet = net != null ? r.DataCableNetwork == net : r.ReferenceId == rack.ReferenceId;
                if (!sameNet) continue;
                if (!r.IsEffectivelyOnline) continue;
                var structs = r.RailBoard?.Structures;
                if (structs == null) continue;
                for (int i = 0; i < structs.Count; i++)
                {
                    if (structs[i] is IMsrStorageHost sh &&
                        string.Equals(MsrServerGroups.SanitizeGroupName(sh.HostGroupName), cleanCluster, StringComparison.OrdinalIgnoreCase))
                    {
                        onlineSanTb += sh.ComputeHostCapacity().StorageTb;
                    }
                }
            }

            float liveUsedTb = MsrResearchEngine.GetGroupRdStorageUsedTb(scopeId, cleanCluster);
            for (int i = 0; i < MsrHypervisorContext.ActiveContracts.Count; i++)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[i];
                if (c.Phase == MsrContractPhase.Terminating && !c.IsInOffboardNotice) continue;
                if (c.AnchorRackRefId != 0L && net != null)
                {
                    bool netMatch = false;
                    foreach (MsrRack12U r in MsrRack12U.ActiveRacks)
                    {
                        if (r != null && !r.IsBeingDestroyed && r.DataCableNetwork == net && r.ReferenceId == c.AnchorRackRefId)
                        {
                            netMatch = true;
                            break;
                        }
                    }
                    if (!netMatch) continue;
                }
                else if (c.AnchorRackRefId != 0L && c.AnchorRackRefId != rack.ReferenceId)
                {
                    continue;
                }

                if (string.Equals(c.GroupName, cleanCluster, StringComparison.OrdinalIgnoreCase))
                    liveUsedTb += c.TotalLiveStorageTb;
                if (c.Phase == MsrContractPhase.Migrating &&
                    string.Equals(c.MigratingToGroup, cleanCluster, StringComparison.OrdinalIgnoreCase) &&
                    (c.MigratingToScopeId == 0L || c.MigratingToScopeId == scopeId))
                    liveUsedTb += c.TotalLiveStorageTb * c.MigrationFraction;
            }

            return liveUsedTb > 0.01f && (onlineSanTb - netRemoveTb) < (liveUsedTb - 0.01f);
        }

        private static long FindGroupAnchorRackId(MsrNetworkSnapshot snap, string groupName)
        {
            if (snap == null) return 0L;
            long scopeId = MsrHypervisorContext.GetNetworkScopeId(snap);
            if (scopeId > 0L) return scopeId;
            for (int i = 0; i < snap.Groups.Count; i++)
            {
                if (string.Equals(snap.Groups[i].GroupName, groupName, StringComparison.OrdinalIgnoreCase) &&
                    snap.Groups[i].Members.Count > 0)
                    return snap.Groups[i].Members[0].Rack.ReferenceId;
            }
            return snap.Racks.Count > 0 ? snap.Racks[0].ReferenceId : 0L;
        }
    }
}
