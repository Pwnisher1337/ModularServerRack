using System;
using System.Collections.Generic;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Step C (strict single-host VM placement, MHz contention, Dedicated floor checks,
    /// SLA health progression, Autonomous Dedicated &amp; Hybrid Scaling orchestrators, and Batch progression)
    /// plus orphaned contract degradation.
    /// </summary>
    internal static class MsrWorkloadSlaEvaluator
    {
        // Stationeers-paced SLA timing: immediate 0 Cr/hr suspension on severe fault, with realistic
        // 9–16 minute physical repair windows to print parts, swap on workbench, or fix room cooling.
        public const float StandardSevereDropPerSec = 0.10f; // 100% -> 80% in 3m 20s, -> 0% breach in 16m 40s
        public const float StrictSevereDropPerSec   = 0.18f; // 100% -> 80% in 1m 51s, -> 0% breach in  9m 15s
        public const float MildDropPerSec           = 0.08f; // Gently settles toward 85% floor
        public const float HealthyRecoveryPerSec    = 0.50f; // +30% SLA/min once fixed

        public static float GetSevereDropRatePerSec(MsrActiveContract c)
        {
            float baseRate = (c != null && (c.StrictZeroThrottle || c.RequiresBlackBoxL2 || c.Tier >= 3))
                ? StrictSevereDropPerSec
                : StandardSevereDropPerSec;
            return baseRate * MsrDifficultyProfile.SlaDecayMult;
        }

        public static float EstimateSecondsToBreach(MsrActiveContract c)
        {
            if (c == null || c.Mode != MsrWorkloadMode.SlaContinuous) return 0f;
            float rate = GetSevereDropRatePerSec(c);
            return rate > 0.001f ? (c.SlaHealth / rate) : 0f;
        }

        private static int ComputeFreqDisplayBucket(float dispMhz)
        {
            return dispMhz >= 1_000_000f
                ? (300_000_000 + Mathf.RoundToInt(dispMhz / 10_000f))
                : dispMhz >= 10_000f
                    ? (200_000_000 + Mathf.RoundToInt(dispMhz / 100f))
                    : dispMhz >= 1000f
                        ? (100_000_000 + Mathf.RoundToInt(dispMhz / 10f))
                        : Mathf.RoundToInt(dispMhz);
        }

        private sealed class ContractPrepState
        {
            public MsrActiveContract Contract;
            public PlacedContractEval Eval;
            public bool PinOk;
            public bool BlackBoxOk;
            public bool StorageOk;
            public float CloneSpeedMult;
            public float WanScale;
            public int MaxContractClones;
            public int ActiveContractClones;
            public List<MsrComputeHostSlot> Hosts;
            public List<MsrVmInstance> EligibleVms;
            public List<MsrVmInstance> FinishedShutdowns;

            public void Reset()
            {
                Contract = null;
                Eval = null;
                PinOk = false;
                BlackBoxOk = false;
                StorageOk = false;
                CloneSpeedMult = 1f;
                WanScale = 1f;
                MaxContractClones = 2;
                ActiveContractClones = 0;
                Hosts = null;
                if (EligibleVms != null) EligibleVms.Clear();
                if (FinishedShutdowns != null) FinishedShutdowns.Clear();
            }
        }

        private sealed class PlacedVmEval
        {
            public MsrVmInstance Vm;
            public MsrComputeHostSlot Host;
            public float HostPerf;
            public bool HostThrottling;
            public float MaxClipFraction;

            public void Reset()
            {
                Vm = null;
                Host = null;
                HostPerf = 1f;
                HostThrottling = false;
                MaxClipFraction = 0f;
            }
        }

        private sealed class PlacedContractEval
        {
            public MsrActiveContract Contract;
            public bool NoLanSwitches;
            public bool PartialLanOversubscribed;
            public bool CoreRequiredMissing;
            public bool CoreTrunkShortfall;
            public bool DedicatedFwFault;
            public string DedicatedFwFaultNote = string.Empty;
            public bool FirewallInspectSaturated;
            public float AddedNetworkDelayMs;
            public float PreFirewallWanScale = 1f;
            public bool LanOk => !NoLanSwitches && !PartialLanOversubscribed && !CoreRequiredMissing && !CoreTrunkShortfall;
            public bool WanTierOk;
            public bool WanBwOk;
            public bool VlanInternalBlocked;
            public bool VlanIsolationViolation;
            public bool VlanQosThrottled;
            public int VlanQosCapPct = 100;
            public int MaintenanceParkedVms;
            public bool BridgedAirGapBroken;
            public bool SanFull;
            public bool HasStorage = true;
            public bool VolumeNeedsResync;
            public bool VolumeOfflineUnreachable;
            public float ContractSanDelayMs;
            public bool PinOk = true;
            public bool BlackBoxOk = true;
            public bool StorageOk = true;
            public float DiurnalMult = 1f;
            public int OfflineVms;
            public int ProvisioningVms;
            public int StoppingVms;
            public float BestHostClockGhz;
            public float WorstThermalPerf;
            public bool AnyThrottling;
            public float BatchExpectedWorkerMhz;
            public float BatchDeliveredWorkerMhz;
            public float OfflineWorkerDemandMhz;
            public readonly List<PlacedVmEval> OperationalVms = new List<PlacedVmEval>(8);

            public void Reset(Stack<PlacedVmEval> vmEvalPool)
            {
                Contract = null;
                NoLanSwitches = false;
                PartialLanOversubscribed = false;
                CoreRequiredMissing = false;
                CoreTrunkShortfall = false;
                DedicatedFwFault = false;
                DedicatedFwFaultNote = string.Empty;
                FirewallInspectSaturated = false;
                AddedNetworkDelayMs = 0f;
                PreFirewallWanScale = 1f;
                WanTierOk = false;
                WanBwOk = false;
                VlanInternalBlocked = false;
                VlanIsolationViolation = false;
                VlanQosThrottled = false;
                VlanQosCapPct = 100;
                MaintenanceParkedVms = 0;
                BridgedAirGapBroken = false;
                SanFull = false;
                HasStorage = true;
                VolumeNeedsResync = false;
                VolumeOfflineUnreachable = false;
                ContractSanDelayMs = 0f;
                PinOk = true;
                BlackBoxOk = true;
                StorageOk = true;
                DiurnalMult = 1f;
                OfflineVms = 0;
                ProvisioningVms = 0;
                StoppingVms = 0;
                BestHostClockGhz = 0f;
                WorstThermalPerf = 1f;
                AnyThrottling = false;
                BatchExpectedWorkerMhz = 0f;
                BatchDeliveredWorkerMhz = 0f;
                OfflineWorkerDemandMhz = 0f;
                for (int i = 0; i < OperationalVms.Count; i++)
                {
                    if (OperationalVms[i] != null)
                    {
                        OperationalVms[i].Reset();
                        vmEvalPool.Push(OperationalVms[i]);
                    }
                }
                OperationalVms.Clear();
            }
        }

        // Reusable zero-GC scratch containers for the 0.5 s simulation tick
        private static readonly Dictionary<string, float> _liveCustByGroup = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, float> _groupTotalCpuMhz = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, float> _groupDemandCpuMhz = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, float> _groupSanIoDelayMs = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<long, MsrComputeHostSlot> _hostSlotByRefId = new Dictionary<long, MsrComputeHostSlot>(256);
        private static readonly Dictionary<long, string> _hostGroupByRefId = new Dictionary<long, string>(256);
        private static readonly List<ContractPrepState> _prepStatesScratch = new List<ContractPrepState>(64);
        private static readonly List<PlacedContractEval> _placedContractsScratch = new List<PlacedContractEval>(64);
        private static readonly Dictionary<string, List<MsrVmInstance>> _eligibleByGroup = new Dictionary<string, List<MsrVmInstance>>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<MsrVmInstance> _groupPackSubsetScratch = new List<MsrVmInstance>(128);
        private static readonly List<MsrVmInstance> _fastPathCommittedScratch = new List<MsrVmInstance>(128);
        private static readonly HashSet<MsrVmInstance> _offlinePinnedVmsScratch = new HashSet<MsrVmInstance>();
        private static readonly Dictionary<MsrVmInstance, float> _vmEstMhzByVm = new Dictionary<MsrVmInstance, float>(256);
        private static readonly Dictionary<MsrVmInstance, int> _vmTierByVm = new Dictionary<MsrVmInstance, int>(256);
        private static readonly Dictionary<MsrVmInstance, MsrComputeHostSlot> _placedHostByVm = new Dictionary<MsrVmInstance, MsrComputeHostSlot>(256);
        private static readonly HashSet<string> _scaleRoleSetScratch = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static readonly Stack<ContractPrepState> _prepPool = new Stack<ContractPrepState>(64);
        private static readonly Stack<PlacedContractEval> _contractEvalPool = new Stack<PlacedContractEval>(64);
        private static readonly Stack<PlacedVmEval> _vmEvalPool = new Stack<PlacedVmEval>(256);
        private static readonly Stack<List<MsrVmInstance>> _vmScratchListPool = new Stack<List<MsrVmInstance>>(64);
        private static readonly Dictionary<int, float> _vlanDemandWanScratch = new Dictionary<int, float>(16);
        private static readonly Dictionary<int, int> _vlanContractCountScratch = new Dictionary<int, int>(16);
        private static readonly List<long> _maintKeysScratch = new List<long>(32);
        private static readonly List<MsrVmInstance> _maintVmsScratch = new List<MsrVmInstance>(32);
        private static readonly Dictionary<long, (int freeCpu, int freeRam, int freeGpu, int freeVram)> _maintPeerCapScratch =
            new Dictionary<long, (int, int, int, int)>(32);

        private static List<MsrVmInstance> RentScratchVmList() =>
            _vmScratchListPool.Count > 0 ? _vmScratchListPool.Pop() : new List<MsrVmInstance>(8);

        private static void ReturnScratchVmList(List<MsrVmInstance> list)
        {
            if (list == null) return;
            list.Clear();
            _vmScratchListPool.Push(list);
        }

        public static void TickOrphanedContracts(
            List<MsrActiveContract> orphanedContracts, float dt, List<MsrActiveContract> toRemove)
        {
            for (int i = 0; i < orphanedContracts.Count; i++)
            {
                MsrActiveContract c = orphanedContracts[i];
                c.HealthNote = $"Group '{c.GroupName}' offline (no reachable racks)";
                c.SlaFaultSeverity = MsrSlaFaultSeverity.SevereFault;
                c.LiveUsageIndex = MsrMeteredBilling.MinUsageIndex;
                c.LiveRateCrHr = 0f;
                c.LiveExtraStorageIoGbps = 0f;
                if (c.IsDedicatedGroup && c.Phase != MsrContractPhase.Downloading)
                    c.IsDedicatedFloorBreached = true;
                for (int v = 0; v < c.Vms.Count; v++)
                {
                    c.Vms[v].Status = MsrVmStatus.Offline;
                    c.Vms[v].HostComputeRefId = 0L;
                    c.Vms[v].HostComputeName = string.Empty;
                    c.Vms[v].HostRackName = string.Empty;
                    c.Vms[v].StatusNote = "Group unreachable";
                    MsrLivingVmSim.ZeroVmLiveTelemetry(c.Vms[v]);
                }
                DegradeOrphanedContract(c, dt, toRemove);
            }
        }

        public static void EvaluateBucketGroupSanState(MsrNetworkBucket net, List<MsrActiveContract> contracts)
        {
            if (net == null) return;
            net.SanFullGroups.Clear();

            var liveCustByGroup = _liveCustByGroup;
            liveCustByGroup.Clear();
            foreach (string g in net.AllGroupNames)
                liveCustByGroup[g] = 0f;

            if (contracts != null)
            {
                for (int i = 0; i < contracts.Count; i++)
                {
                    MsrActiveContract c = contracts[i];
                    if (!string.IsNullOrEmpty(c.GroupName) && (c.Phase != MsrContractPhase.Terminating || c.IsInOffboardNotice))
                        liveCustByGroup[c.GroupName] = (liveCustByGroup.TryGetValue(c.GroupName, out float cur) ? cur : 0f) + c.TotalLiveStorageTb;
                    if (c.Phase == MsrContractPhase.Migrating &&
                        (c.MigratingToScopeId == 0L || c.MigratingToScopeId == net.ScopeId) &&
                        !string.IsNullOrEmpty(c.MigratingToGroup))
                    {
                        liveCustByGroup[c.MigratingToGroup] = (liveCustByGroup.TryGetValue(c.MigratingToGroup, out float migCur) ? migCur : 0f) + c.TotalLiveStorageTb * c.MigrationFraction;
                    }
                }
            }

            // Include incoming cross-site live migrations targeting this bucket's ScopeId so SAN checks account for reserved space
            for (int i = 0; i < MsrHypervisorContext.ActiveContracts.Count; i++)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[i];
                if (c.Phase == MsrContractPhase.Migrating &&
                    c.MigratingToScopeId != 0L &&
                    c.MigratingToScopeId == net.ScopeId &&
                    !net.RackIds.Contains(c.AnchorRackRefId) &&
                    !string.IsNullOrEmpty(c.MigratingToGroup))
                {
                    liveCustByGroup[c.MigratingToGroup] = (liveCustByGroup.TryGetValue(c.MigratingToGroup, out float cmCur) ? cmCur : 0f) + c.TotalLiveStorageTb * c.MigrationFraction;
                }
            }

            foreach (var kv in liveCustByGroup)
            {
                string g = kv.Key;
                float onlineTb = net.StorageTbByGroup.TryGetValue(g, out float cap) ? cap : 0f;
                float liveTotalTb = kv.Value + MsrResearchEngine.GetGroupRdStorageUsedTb(net.ScopeId, g);
                string key = MsrHypervisorContext.MakeScopedGroupKey(net.ScopeId, g);
                bool wasFull = !string.IsNullOrEmpty(key) && MsrHypervisorContext.GroupSanFullActive.Contains(key);
                bool isFull;
                if (net.StorageByGroup.TryGetValue(g, out var storList) && storList != null && storList.Count > 0)
                {
                    bool anyArrayTracked = false;
                    bool anyOnlineArray = false;
                    bool anyOnlineHealthyWithFreeSpace = false;
                    for (int si = 0; si < storList.Count; si++)
                    {
                        if (MsrHypervisorContext.GetHostMaintenanceState(storList[si].HostRefId) != MsrHostMaintenanceState.Active)
                            continue;
                        MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(storList[si].HostRefId);
                        if (arr != null)
                        {
                            anyArrayTracked = true;
                            if (arr.IsOnlineThisTick && arr.Health != MsrArrayHealth.Offline && arr.Health != MsrArrayHealth.Empty && arr.UsableTb > 0.01f)
                            {
                                anyOnlineArray = true;
                                if (!arr.IsSanFull && arr.UsableTb > 0.05f && arr.LiveUsedTb < arr.UsableTb - 0.01f)
                                    anyOnlineHealthyWithFreeSpace = true;
                            }
                        }
                    }
                    isFull = anyArrayTracked
                        ? (anyOnlineArray ? !anyOnlineHealthyWithFreeSpace : (liveTotalTb > 0.01f))
                        : (onlineTb > 0.01f && (liveTotalTb >= onlineTb - 0.005f || (wasFull && liveTotalTb >= onlineTb * 0.995f)));
                }
                else
                {
                    isFull = onlineTb > 0.01f && (liveTotalTb >= onlineTb - 0.005f || (wasFull && liveTotalTb >= onlineTb * 0.995f));
                }
                if (!string.IsNullOrEmpty(key))
                {
                    if (isFull) MsrHypervisorContext.GroupSanFullActive.Add(key);
                    else MsrHypervisorContext.GroupSanFullActive.Remove(key);
                }
                if (isFull) net.SanFullGroups.Add(g);
            }
        }

        public static void TickNetworkVmPlacementAndSla(
            MsrNetworkBucket net, List<MsrActiveContract> contracts, float dt, List<MsrActiveContract> toRemove)
        {
            var groupTotalCpuMhz = _groupTotalCpuMhz;
            var groupDemandCpuMhz = _groupDemandCpuMhz;
            groupTotalCpuMhz.Clear();
            groupDemandCpuMhz.Clear();
            _groupSanIoDelayMs.Clear();
            _hostSlotByRefId.Clear();
            _hostGroupByRefId.Clear();

            foreach (var kv in net.ComputeByGroup)
            {
                float totalMhz = 0f;
                List<MsrComputeHostSlot> hlist = kv.Value;
                for (int i = 0; i < hlist.Count; i++)
                {
                    MsrComputeHostSlot slot = hlist[i];
                    totalMhz += slot.TotalCpuMhz;
                    if (slot.Host != null && slot.Host.HostRefId != 0L)
                    {
                        _hostSlotByRefId[slot.Host.HostRefId] = slot;
                        _hostGroupByRefId[slot.Host.HostRefId] = kv.Key;
                    }
                }
                groupTotalCpuMhz[kv.Key] = totalMhz;
                groupDemandCpuMhz[kv.Key] = 0f;
            }

            void RecordContractSanUsage(MsrActiveContract con)
            {
                if (!string.IsNullOrEmpty(con.GroupName))
                {
                    net.StorageUsedTbByGroup[con.GroupName] = (net.StorageUsedTbByGroup.TryGetValue(con.GroupName, out float u) ? u : 0f) + con.TotalStorageTb;
                    net.StorageLiveTbByGroup[con.GroupName] = (net.StorageLiveTbByGroup.TryGetValue(con.GroupName, out float lu) ? lu : 0f) + con.TotalLiveStorageTb;
                }
                if (con.Phase == MsrContractPhase.Migrating &&
                    !string.IsNullOrEmpty(con.MigratingToGroup) &&
                    (con.MigratingToScopeId == 0L || con.MigratingToScopeId == net.ScopeId))
                {
                    net.StorageUsedTbByGroup[con.MigratingToGroup] = (net.StorageUsedTbByGroup.TryGetValue(con.MigratingToGroup, out float mu) ? mu : 0f) + con.TotalStorageTb;
                    net.StorageLiveTbByGroup[con.MigratingToGroup] = (net.StorageLiveTbByGroup.TryGetValue(con.MigratingToGroup, out float mlu) ? mlu : 0f) + con.TotalLiveStorageTb * con.MigrationFraction;
                }
            }

            float remainingWanGbps = net.TotalWanBandwidthGbps;
            float remWanAtLeastT4 = net.WanFabric.TieredWan.EffectiveAtLeastT4;
            float remWanAtLeastT3 = net.WanFabric.TieredWan.EffectiveAtLeastT3;
            float remWanAtLeastT2 = net.WanFabric.TieredWan.EffectiveAtLeastT2;
            float remWanAtLeastT1 = net.WanFabric.TieredWan.EffectiveAtLeastT1;
            // Fallback when TieredWan wasn't populated (e.g. unit test / synthetic bucket)
            if (remWanAtLeastT1 <= 0.001f && remainingWanGbps > 0.001f)
            {
                remWanAtLeastT1 = remainingWanGbps;
                if (net.BestWanTier >= 2) remWanAtLeastT2 = remainingWanGbps;
                if (net.BestWanTier >= 3) remWanAtLeastT3 = remainingWanGbps;
                if (net.BestWanTier >= 4) remWanAtLeastT4 = remainingWanGbps;
            }
            float totalEffectiveRunningWanGbps = 0f;
            _vlanDemandWanScratch.Clear();
            _vlanContractCountScratch.Clear();
            for (int ci = 0; ci < contracts.Count; ci++)
            {
                MsrActiveContract tc = contracts[ci];
                int vId = MsrVlanConfig.ClampVlanId(tc.VlanId);
                if (tc.Phase != MsrContractPhase.Terminating || tc.IsInOffboardNotice)
                    _vlanContractCountScratch[vId] = (_vlanContractCountScratch.TryGetValue(vId, out int vc) ? vc : 0) + 1;

                if (tc.Phase != MsrContractPhase.Downloading && tc.Phase != MsrContractPhase.Uploading &&
                    (tc.Phase != MsrContractPhase.Terminating || tc.IsInOffboardNotice) && tc.TotalWanGbps > 0.01f)
                {
                    float tcWan = tc.GetOfferedWanGbps();
                    if (tcWan > 0.001f)
                        _vlanDemandWanScratch[vId] = (_vlanDemandWanScratch.TryGetValue(vId, out float vd) ? vd : 0f) + tcWan;
                }
            }

            // Compute effective site WAN demand AFTER per-VLAN QoS ceilings so a capped bulk VLAN
            // cannot saturate the Site's WAN pipe and starve priority/uncapped VLANs.
            foreach (var vkv in _vlanDemandWanScratch)
            {
                MsrVlanConfig vCfg = MsrHypervisorContext.GetSiteVlan(net.ScopeId, vkv.Key);
                if (vCfg != null && vCfg.RoutingMode == MsrVlanRoutingMode.InternalSanOnly)
                    continue;
                int capPct = vCfg != null ? vCfg.WanQosCapPct : 100;
                float effVlanDemand = capPct < 100
                    ? Math.Min(vkv.Value, net.TotalWanBandwidthGbps * (capPct * 0.01f))
                    : vkv.Value;
                totalEffectiveRunningWanGbps += effVlanDemand;
            }

            float wanAvailScale = net.TotalWanBandwidthGbps <= 0.001f
                ? 0f
                : (totalEffectiveRunningWanGbps > net.TotalWanBandwidthGbps
                    ? Mathf.Clamp01(net.TotalWanBandwidthGbps / totalEffectiveRunningWanGbps)
                    : 1f);

            // Pass 1A: Evaluate contract network/SAN gates, advance draining Shutdown VMs, and collect
            //          eligible operational VMs grouped by Server Group.
            float timeOfDay01 = MsrHypervisorContext.GetNormalizedTimeOfDay01();
            var prepStates = _prepStatesScratch;
            var eligibleByGroup = _eligibleByGroup;
            var vmEstMhzByVm = _vmEstMhzByVm;
            var vmTierByVm = _vmTierByVm;
            prepStates.Clear();
            eligibleByGroup.Clear();
            vmEstMhzByVm.Clear();
            vmTierByVm.Clear();
            _offlinePinnedVmsScratch.Clear();

            for (int ci = 0; ci < contracts.Count; ci++)
            {
                MsrActiveContract c = contracts[ci];
                c.AgeSeconds += dt;
                float diurnalMult = MsrLivingVmSim.EvaluateDiurnalMultiplier(c.DiurnalProfile, c.ContractId, timeOfDay01);
                float calWaveMult = c.Mode == MsrWorkloadMode.SlaContinuous
                    ? MsrCalendarAndMarketMath.EvaluateCalendarLoadMultiplier(c.Path, MsrGlobalMarketEngine.WorldCalendarSeconds)
                    : 1.0f;
                float effectiveWaveMult = diurnalMult * calWaveMult;
                bool hasBoundExtents = c.VolumeExtents.Count > 0;
                bool extNeedsResync = false;
                bool extOfflineUnreachable = false;
                bool extSanFull = false;
                float extIoCapGBps = 0f;
                if (hasBoundExtents)
                {
                    MsrStorageVolumeReconciler.ComputeExtentListSanState(
                        c.VolumeExtents, net, c.GroupName,
                        out extNeedsResync, out extOfflineUnreachable, out extSanFull, out _, out _, out extIoCapGBps);
                }
                else
                {
                    extSanFull = net.SanFullGroups.Contains(c.GroupName);
                }
                bool groupSanFull = hasBoundExtents ? extSanFull : net.SanFullGroups.Contains(c.GroupName);
                float grpPhysTb = net.StorageTbByGroup.TryGetValue(c.GroupName, out float gpt) ? gpt : 0f;
                bool storageQuiescedMaint = hasBoundExtents && MsrStorageVolumeScheduler.IsContractQuiescedOnMaintenanceStorage(c);
                bool awaitingFailoverOrCutover = c.AwaitingReplicaFailover || c.ReplicaFailoverCutoverRemainingSec > 0.01f;
                bool storageOk = !awaitingFailoverOrCutover && (c.TotalStorageTb <= 0.01f || storageQuiescedMaint ||
                    (hasBoundExtents ? (!extNeedsResync && !extOfflineUnreachable && extIoCapGBps > 0.001f) : grpPhysTb > 0.01f));

                float contractFill01 = c.TotalStorageTb > 0.01f ? Mathf.Clamp01(c.TotalLiveStorageTb / c.TotalStorageTb) : 0.50f;
                MsrWorkloadDirector.StepContract(
                    c, dt, timeOfDay01, MsrGlobalMarketEngine.WorldCalendarSeconds, contractFill01,
                    emergencyCompaction: groupSanFull);

                bool sanDedupUnlocked = MsrResearchEngine.IsUnlocked(MsrResearchNodeId.SanDedupT2);
                bool blockDiskGrowth = groupSanFull || !storageOk || storageQuiescedMaint;
                MsrLivingVmSim.StepContractAndVmStorage(
                    c, dt, MsrHypervisorContext.SimClockSeconds,
                    diurnalMult: effectiveWaveMult, blockDiskGrowth: blockDiskGrowth, emergencyCompaction: groupSanFull,
                    out float extraCompactionIo,
                    out float contractDeltaLiveTb,
                    diskGrowthMult: sanDedupUnlocked ? 0.88f : 1.0f,
                    compactionSpeedMult: sanDedupUnlocked ? 1.25f : 1.0f);

                if (hasBoundExtents && !blockDiskGrowth && contractDeltaLiveTb > 0.0005f &&
                    c.Phase != MsrContractPhase.Downloading && c.Phase != MsrContractPhase.Uploading && c.Phase != MsrContractPhase.Terminating)
                {
                    float effThin = MsrHypervisorContext.NormalizeSanThinRatio(MsrHypervisorContext.GetGroupSanThinRatio(net.ScopeId, c.GroupName));
                    MsrStorageVolumeReconciler.TryApplyOrganicEmptyVdevGrowth(
                        c, net, Math.Max(0f, c.TotalLiveStorageTb - contractDeltaLiveTb), contractDeltaLiveTb, effThin);
                }

                if (c.BatchCheckpointBurstRemainingSec > 0f)
                    c.BatchCheckpointBurstRemainingSec = Math.Max(0f, c.BatchCheckpointBurstRemainingSec - dt);

                if (c.Phase == MsrContractPhase.Downloading || c.Phase == MsrContractPhase.Uploading)
                {
                    c.IsDedicatedFloorBreached = false;
                    c.SlaFaultSeverity = MsrSlaFaultSeverity.Nominal;
                    c.LiveUsageIndex = 1f;
                    c.LiveRateCrHr = 0f;
                    c.LiveExtraStorageIoGbps = 0f;
                    c.LiveExtraStorageReadGBps = 0f;
                    c.LiveExtraStorageWriteGBps = 0f;
                    c.TotalLiveReadGBps = 0f;
                    c.TotalLiveWriteGBps = 0f;
                    c.WorstVmDelayMs = 0f;
                    c.GroupSanIoDelayMs = 0f;
                    for (int vi = 0; vi < c.Vms.Count; vi++)
                        MsrLivingVmSim.ZeroVmLiveTelemetry(c.Vms[vi]);

                    RecordContractSanUsage(c);

                    if (c.Mode == MsrWorkloadMode.BatchJob)
                    {
                        c.BatchDeadlineRemainingSec -= dt;
                        if (c.BatchDeadlineRemainingSec <= 0f)
                            MsrContractBillingService.FailContract(c, "Batch deadline missed during transfer", toRemove);
                    }
                    continue;
                }

                bool noLanSwitches = net.TotalLanMaxServers <= 0;
                bool partialLanOversub = !noLanSwitches && net.LanShortfall;
                bool coreRequiredMissing = net.Fabric.Core.CoreRequiredMissing;
                bool coreTrunkShortfall = net.Fabric.Core.TrunkShortfall;
                float tierAvailWan = c.MinWanTier >= 4 ? remWanAtLeastT4
                                   : c.MinWanTier == 3 ? remWanAtLeastT3
                                   : c.MinWanTier == 2 ? remWanAtLeastT2
                                   : remWanAtLeastT1;
                bool wanTierOk = c.MinWanTier <= 0 ||
                                 net.WanFabric.TieredWan.GetEffectiveGbpsForMinTier(c.MinWanTier) > 0.01f ||
                                 (net.WanFabric.TieredWan.TotalEffectiveGbps <= 0.001f && net.BestWanTier >= c.MinWanTier);

                // Layer 3 Security: Per-Enclave Dedicated Firewall OR Shared Site Firewalls
                bool dedicatedFwFault = false;
                string dedicatedFwFaultNote = string.Empty;
                float fwInspectLatencyMs = 0f;
                float fwWanThrottle = 1.0f;
                bool pinOk;
                bool blackBoxOk;
                bool usingDedicatedFw = c.DedicatedFirewallRefId != 0L;

                if (usingDedicatedFw)
                {
                    if (net.Fabric.TryGetFirewallNode(c.DedicatedFirewallRefId, out MsrFirewallNode dedFw) &&
                        dedFw.IsOperational && dedFw.IsDedicated &&
                        (dedFw.BoundContractId == c.ContractId || dedFw.BoundContractId == 0))
                    {
                        pinOk = !c.RequiresPinFirewall || dedFw.HasPin;
                        blackBoxOk = !c.RequiresBlackBoxL2 || dedFw.IsHardenedL2;
                        net.Fabric.GetPrevDedicatedFirewallPhysics(c.DedicatedFirewallRefId, out fwInspectLatencyMs, out fwWanThrottle);
                    }
                    else
                    {
                        dedicatedFwFault = true;
                        dedicatedFwFaultNote = "Dedicated 1U Firewall Appliance offline / unpopulated!";
                        pinOk = false;
                        blackBoxOk = false;
                        fwWanThrottle = 0f;
                    }
                }
                else
                {
                    if (c.RequiresDedicatedFirewall && !c.IsLegacyNetworkGrace && net.Fabric.HasEnterpriseAppliances)
                    {
                        dedicatedFwFault = true;
                        dedicatedFwFaultNote = "Requires Dedicated 1U Firewall Appliance enclave";
                    }
                    bool sharedPinOnline = net.AllOnlineSharedFirewallsPinned;
                    pinOk = !c.RequiresPinFirewall || sharedPinOnline;
                    blackBoxOk = !c.RequiresBlackBoxL2 || net.SecurityLevel == MsrSecurityLevel.HardenedBlackBox;
                    fwInspectLatencyMs = net.Fabric.PrevSharedFirewallLatencyMs;
                    fwWanThrottle = net.Fabric.PrevSharedFirewallWanThrottle;
                }

                int cVlanId = MsrVlanConfig.ClampVlanId(c.VlanId);
                MsrVlanConfig vlanCfg = MsrNetworkBridgeMergeService.GetEffectiveSiteVlanForContract(net, c);
                bool vlanInternalBlocked = vlanCfg != null && vlanCfg.RoutingMode == MsrVlanRoutingMode.InternalSanOnly && c.TotalWanGbps > 0.01f;
                if (vlanCfg != null && vlanCfg.RoutingMode == MsrVlanRoutingMode.FirewallPin)
                {
                    bool routePinOk = usingDedicatedFw
                        ? (!dedicatedFwFault && net.Fabric.TryGetFirewallNode(c.DedicatedFirewallRefId, out var df) && df.IsOperational && df.HasPin)
                        : net.AllOnlineSharedFirewallsPinned;
                    if (!routePinOk) pinOk = false;
                }
                if (vlanCfg != null && vlanCfg.RoutingMode == MsrVlanRoutingMode.AirGapEnclave)
                {
                    bool routeL2Ok = usingDedicatedFw
                        ? (!dedicatedFwFault && net.Fabric.TryGetFirewallNode(c.DedicatedFirewallRefId, out var df) && df.IsHardenedL2)
                        : (net.SecurityLevel == MsrSecurityLevel.HardenedBlackBox);
                    if (!routeL2Ok) blackBoxOk = false;
                }

                int contractsOnVlan = _vlanContractCountScratch.TryGetValue(cVlanId, out int cvc) ? cvc : 1;
                bool vlanIsolationViolation =
                    ((c.IsDedicatedGroup || c.RequiresBlackBoxL2) && (vlanCfg == null || vlanCfg.TenancyMode != MsrVlanTenancyMode.SingleClientIsolated)) ||
                    (vlanCfg != null && vlanCfg.TenancyMode == MsrVlanTenancyMode.SingleClientIsolated && contractsOnVlan > 1);

                bool vlanQosThrottled = false;
                int vlanQosCapPct = vlanCfg != null ? vlanCfg.WanQosCapPct : 100;
                float contractOfferedWan = c.GetOfferedWanGbps();
                float preFirewallWanScale = vlanInternalBlocked ? 0f : wanAvailScale;
                float contractWanScale = vlanInternalBlocked ? 0f : Math.Min(wanAvailScale, fwWanThrottle);
                float effectiveContractWanDraw = vlanInternalBlocked ? 0f : contractOfferedWan * fwWanThrottle;
                if (!vlanInternalBlocked && vlanQosCapPct < 100 && contractOfferedWan > 0.01f)
                {
                    float vlanCeiling = net.TotalWanBandwidthGbps * (vlanQosCapPct * 0.01f);
                    float vlanDemand = _vlanDemandWanScratch.TryGetValue(cVlanId, out float vd) ? vd : contractOfferedWan;
                    if (vlanDemand > vlanCeiling * 1.02f)
                    {
                        vlanQosThrottled = true;
                        float vlanScale = vlanCeiling > 0.001f ? Mathf.Clamp01(vlanCeiling / vlanDemand) : 0f;
                        preFirewallWanScale = Math.Min(preFirewallWanScale, vlanScale);
                        contractWanScale = Math.Min(contractWanScale, vlanScale);
                        effectiveContractWanDraw = contractOfferedWan * Math.Min(vlanScale, fwWanThrottle);
                    }
                }

                bool siteHasWan = net.TotalWanBandwidthGbps > 0.001f;
                bool wanBwOk = c.TotalWanGbps <= 0.01f ||
                               (!vlanInternalBlocked &&
                                siteHasWan &&
                                remainingWanGbps >= effectiveContractWanDraw - 0.05f &&
                                tierAvailWan >= effectiveContractWanDraw - 0.05f);
                // Only deduct bandwidth actually available in the contract's eligible WAN tier pool
                // so a starved T3/T4 contract never drains idle T1/T2 WAN capacity from lower-tier contracts.
                float actualTierDraw = wanTierOk
                    ? Math.Min(effectiveContractWanDraw, Math.Min(remainingWanGbps, tierAvailWan))
                    : 0f;
                if (actualTierDraw > 0.01f)
                {
                    remainingWanGbps = Math.Max(0f, remainingWanGbps - actualTierDraw);
                    remWanAtLeastT1 = Math.Max(0f, remWanAtLeastT1 - actualTierDraw);
                    if (c.MinWanTier >= 2) remWanAtLeastT2 = Math.Max(0f, Math.Min(remWanAtLeastT1, remWanAtLeastT2 - actualTierDraw));
                    else remWanAtLeastT2 = Math.Min(remWanAtLeastT2, remWanAtLeastT1);
                    if (c.MinWanTier >= 3) remWanAtLeastT3 = Math.Max(0f, Math.Min(remWanAtLeastT2, remWanAtLeastT3 - actualTierDraw));
                    else remWanAtLeastT3 = Math.Min(remWanAtLeastT3, remWanAtLeastT2);
                    if (c.MinWanTier >= 4) remWanAtLeastT4 = Math.Max(0f, Math.Min(remWanAtLeastT3, remWanAtLeastT4 - actualTierDraw));
                    else remWanAtLeastT4 = Math.Min(remWanAtLeastT4, remWanAtLeastT3);
                }

                RecordContractSanUsage(c);
                if (!storageOk || storageQuiescedMaint)
                {
                    c.LiveExtraStorageIoGbps = 0f;
                    c.LiveExtraStorageReadGBps = 0f;
                    c.LiveExtraStorageWriteGBps = 0f;
                }
                else
                {
                    if (extraCompactionIo > 0f)
                    {
                        net.StorageActiveIoByGroup[c.GroupName] = (net.StorageActiveIoByGroup.TryGetValue(c.GroupName, out float usedIo) ? usedIo : 0f) + extraCompactionIo;
                        net.ActiveLanTrafficGBps += extraCompactionIo * (2.5f / 8f);
                        MsrStorageVolumeReconciler.AddContractLiveReadWriteIoToExtents(
                            c, net, c.LiveExtraStorageReadGBps, c.LiveExtraStorageWriteGBps, dt);
                        if (!groupSanFull && c.LiveExtraStorageWriteGBps > 0.0001f)
                            MsrDiskWearService.RecordContractWrittenGb(c, net, c.LiveExtraStorageWriteGBps * dt, dt);
                    }
                }

                net.ComputeByGroup.TryGetValue(c.GroupName, out var hosts);
                float grpSanIo = net.StorageIoByGroup.TryGetValue(c.GroupName, out float sIoCap) ? sIoCap : 0f;
                int grpStorCount = net.StorageByGroup.TryGetValue(c.GroupName, out var sList) ? sList.Count : 0;
                float lanGBps = net.TotalLanFabricGbps / 8f;
                float cloneSpeedMult = Mathf.Clamp(Math.Min(Math.Max(1.5f, grpSanIo), Math.Max(1.5f, lanGBps)) / 4.0f, 0.55f, 2.2f);
                int maxContractClones = Mathf.Clamp(2 + grpStorCount / 3, 2, 4);

                int activeContractClones = 0;
                for (int vi = 0; vi < c.Vms.Count; vi++)
                {
                    if (c.Vms[vi].Status == MsrVmStatus.Provisioning && c.Vms[vi].LifecycleProgress > 0.001f)
                        activeContractClones++;
                }

                PlacedContractEval eval = _contractEvalPool.Count > 0 ? _contractEvalPool.Pop() : new PlacedContractEval();
                eval.Contract = c;
                eval.NoLanSwitches = noLanSwitches;
                eval.PartialLanOversubscribed = partialLanOversub;
                eval.CoreRequiredMissing = coreRequiredMissing;
                eval.CoreTrunkShortfall = coreTrunkShortfall;
                eval.DedicatedFwFault = dedicatedFwFault;
                eval.DedicatedFwFaultNote = dedicatedFwFaultNote;
                eval.FirewallInspectSaturated = fwWanThrottle < 0.995f && c.TotalWanGbps > 0.01f;
                eval.AddedNetworkDelayMs = net.Fabric.PrevCoreFabricLatencyMs + (c.TotalWanGbps > 0.01f ? fwInspectLatencyMs : 0f);
                eval.PreFirewallWanScale = preFirewallWanScale;
                eval.WanTierOk = wanTierOk;
                eval.WanBwOk = wanBwOk;
                eval.VlanInternalBlocked = vlanInternalBlocked;
                eval.VlanIsolationViolation = vlanIsolationViolation;
                eval.VlanQosThrottled = vlanQosThrottled;
                eval.VlanQosCapPct = vlanQosCapPct;
                eval.BridgedAirGapBroken = !blackBoxOk && !usingDedicatedFw && net.IsBridgedAirGapBroken;
                eval.SanFull = groupSanFull && c.TotalStorageTb > 0.01f;
                eval.HasStorage = storageOk;
                eval.VolumeNeedsResync = extNeedsResync;
                eval.VolumeOfflineUnreachable = extOfflineUnreachable;
                eval.DiurnalMult = effectiveWaveMult;
                eval.BestHostClockGhz = 0f;
                eval.WorstThermalPerf = 1f;

                ContractPrepState prep = _prepPool.Count > 0 ? _prepPool.Pop() : new ContractPrepState();
                prep.Contract = c;
                prep.Eval = eval;
                prep.PinOk = pinOk;
                prep.BlackBoxOk = blackBoxOk;
                prep.StorageOk = storageOk;
                prep.CloneSpeedMult = cloneSpeedMult;
                prep.WanScale = contractWanScale;
                prep.MaxContractClones = maxContractClones;
                prep.ActiveContractClones = activeContractClones;
                prep.Hosts = hosts;
                if (prep.EligibleVms == null) prep.EligibleVms = RentScratchVmList();

                for (int vi = 0; vi < c.Vms.Count; vi++)
                {
                    MsrVmInstance vm = c.Vms[vi];
                    if (vm.IsDownloadingExpansion)
                    {
                        MsrLivingVmSim.ZeroVmLiveTelemetry(vm);
                        continue;
                    }

                    // Auto-wake VMs that were quiesced purely due to a Maintenance Storage Server as soon as their
                    // volume finishes evacuating onto active SAN storage (while the Maintenance server stays in MAINT!)
                    if (vm.IsMaintenanceParked && !storageQuiescedMaint &&
                        vm.HostComputeRefId != 0L &&
                        MsrHypervisorContext.GetHostMaintenanceState(vm.HostComputeRefId) == MsrHostMaintenanceState.Active)
                    {
                        vm.IsMaintenanceParked = false;
                        vm.Status = MsrVmStatus.Provisioning;
                        vm.LifecycleProgress = 0f;
                        vm.LifecycleDurationSec = 2.5f;
                        vm.StatusNote = "SAN volume evacuated to active pool - resuming...";
                    }

                    if (vm.IsMaintenanceParked || (storageQuiescedMaint && vm.Status != MsrVmStatus.ShuttingDown))
                    {
                        if (storageQuiescedMaint && !vm.IsMaintenanceParked)
                            vm.IsMaintenanceParked = true;
                        vm.Status = MsrVmStatus.Offline;
                        if (!storageQuiescedMaint)
                        {
                            vm.HostComputeRefId = 0L;
                            vm.HostComputeName = string.Empty;
                            vm.HostRackName = string.Empty;
                        }
                        MsrLivingVmSim.ZeroVmLiveTelemetry(vm);
                        vm.StatusNote = storageQuiescedMaint
                            ? "Paused (Storage Server in Maintenance - zero crash penalty)"
                            : "Parked (Host in Maintenance - zero crash penalty)";
                        eval.MaintenanceParkedVms++;
                        continue;
                    }

                    // Graceful Scale-Down / Offboarding VM draining & shutdown (occupies host before new placements!)
                    if (vm.Status == MsrVmStatus.ShuttingDown)
                    {
                        float dur = vm.LifecycleDurationSec > 0.5f ? vm.LifecycleDurationSec : 3.5f;
                        vm.LifecycleProgress = Mathf.Clamp01(vm.LifecycleProgress + dt / dur);
                        if (vm.LifecycleProgress >= 0.999f)
                        {
                            if (prep.FinishedShutdowns == null) prep.FinishedShutdowns = RentScratchVmList();
                            prep.FinishedShutdowns.Add(vm);
                            continue;
                        }

                        eval.StoppingVms++;
                        string drainVerb = c.Phase == MsrContractPhase.Terminating ? "Offboarding off-world" : "Draining sessions";
                        vm.StatusNote = vm.LifecycleProgress < 0.65f
                            ? $"{drainVerb} {vm.LifecycleProgress / 0.65f * 100f:F0}%"
                            : $"Shutting down {(vm.LifecycleProgress - 0.65f) / 0.35f * 100f:F0}%";
                        vm.DemandCpuMhz = MsrContractGenerator.EvaluateVmDemandMhz(c, vm, MsrHypervisorContext.SimClockSeconds, out float dDuty, diurnalMult);
                        vm.LiveCpuDuty = dDuty;
                        vm.ContentionPct = 0f;

                        if (vm.HostComputeRefId != 0L &&
                            _hostSlotByRefId.TryGetValue(vm.HostComputeRefId, out var drainHost) &&
                            _hostGroupByRefId.TryGetValue(vm.HostComputeRefId, out string dhGrp) &&
                            string.Equals(dhGrp, c.GroupName, StringComparison.OrdinalIgnoreCase))
                        {
                            MsrVmClass vmCls = MsrContractGenerator.GetEffectiveVmClass(vm);
                            float hPerf = Mathf.Clamp01(drainHost.PerformanceScale);
                            vm.LiveCpuMhz = vm.DemandCpuMhz * hPerf;
                            vm.DemandGpuMhz = MsrLivingVmSim.EvaluateVmGpuDemand(
                                c, vm, MsrHypervisorContext.SimClockSeconds, diurnalMult, out vm.LiveGpuDuty, out vm.GpuLoadProfile);
                            vm.LiveGpuMhz = vm.DemandGpuMhz * hPerf;
                            vm.HostRunnableCpuMhz = vm.LiveCpuMhz;
                            vm.HostRunnableGpuMhz = vm.LiveGpuMhz;
                            vm.EffectiveDelayMs = 0f;
                            vm.CpuClockOverrunMs = 0f;
                            vm.GpuClockOverrunMs = 0f;
                            vm.IsCpuClockCapped = false;
                            vm.IsGpuClockCapped = false;
                            float drainAct = Mathf.Max(dDuty, vm.LiveGpuDuty);
                            vm.LiveRamGb = MsrLivingVmSim.EvaluateLiveRamGb(c, vm, vmCls, MsrHypervisorContext.SimClockSeconds, drainAct, diurnalMult, dt);
                            MsrLivingVmSim.EvaluateVmNetworkTraffic(c, vm, vmCls, MsrHypervisorContext.SimClockSeconds, drainAct, wanAvailScale, diurnalMult);

                            if (vm.IsHoldingPoolResources)
                            {
                                drainHost.FreeCpu = Math.Max(0, drainHost.FreeCpu - vm.CpuCores);
                                drainHost.FreeRam = Math.Max(0, drainHost.FreeRam - vm.RamGb);
                                drainHost.FreeGpuCores = Math.Max(0, drainHost.FreeGpuCores - vm.GpuCores);
                                drainHost.FreeGpuVram = Math.Max(0, drainHost.FreeGpuVram - vm.GpuVramGb);
                                drainHost.AssignedVmCount++;
                                drainHost.AllocatedCustomerVcpu += vm.CpuCores;
                                drainHost.AllocatedCustomerVgpu += vm.GpuCores;
                                drainHost.UsedCpuMhz += vm.LiveCpuMhz;
                                drainHost.DeliveredCpuMhz += vm.LiveCpuMhz;
                                drainHost.UsedGpuMhz += vm.LiveGpuMhz;
                                drainHost.DeliveredGpuMhz += vm.LiveGpuMhz;
                                drainHost.LiveRamGb += vm.LiveRamGb;
                                if (groupDemandCpuMhz.ContainsKey(c.GroupName))
                                    groupDemandCpuMhz[c.GroupName] += vm.DemandCpuMhz;
                            }
                            net.StorageActiveIoByGroup[c.GroupName] =
                                (net.StorageActiveIoByGroup.TryGetValue(c.GroupName, out float sIo) ? sIo : 0f) + vm.LiveStorageIoGbps;
                            MsrStorageVolumeReconciler.AddContractLiveReadWriteIoToExtents(
                                c, net, vm.LiveStorageReadGBps, vm.LiveStorageWriteGBps, dt);
                            if (vm.LiveStorageWriteGBps > 0.0001f)
                                MsrDiskWearService.RecordContractWrittenGb(c, net, vm.LiveStorageWriteGBps * dt, dt);
                            net.ActiveWanTrafficGBps += vm.LiveWanGbps / 8f;
                            net.ActiveLanTrafficGBps += vm.LiveLanGbps / 8f;

                            if (!MsrHypervisorContext.VmsByHostRefId.TryGetValue(vm.HostComputeRefId, out var drainHostList))
                            {
                                drainHostList = MsrHypervisorContext.RentVmHostList();
                                MsrHypervisorContext.VmsByHostRefId[vm.HostComputeRefId] = drainHostList;
                            }
                            drainHostList.Add(vm);
                        }
                        else
                        {
                            MsrLivingVmSim.ZeroVmLiveTelemetry(vm);
                        }
                        continue;
                    }

                    if (!pinOk || !blackBoxOk || !storageOk || hosts == null || hosts.Count == 0)
                    {
                        vm.Status = MsrVmStatus.Offline;
                        if (!vm.IsHostPinned)
                        {
                            vm.HostComputeRefId = 0L;
                            vm.HostComputeName = string.Empty;
                            vm.HostRackName = string.Empty;
                        }
                        MsrLivingVmSim.ZeroVmLiveTelemetry(vm);
                        vm.StatusNote = !blackBoxOk ? (net.IsBridgedAirGapBroken ? "Air-gap broken (bridged wireless/unsecured firewall)" : "Firewall: set PIN ON + Wireless OFF")
                                      : !pinOk ? "Firewall: enable PIN"
                                      : !storageOk ? (eval.VolumeNeedsResync ? "Volume data lost — replace SSDs & Resync" : eval.VolumeOfflineUnreachable ? "Storage Server offline/unreachable" : "No online Group SAN")
                                      : "No online Compute host";
                        eval.OfflineVms++;
                        if (c.Mode == MsrWorkloadMode.BatchJob)
                        {
                            MsrVmClass offCls = MsrContractGenerator.GetEffectiveVmClass(vm);
                            if (offCls == MsrVmClass.Compute || offCls == MsrVmClass.Accelerator)
                            {
                                eval.OfflineWorkerDemandMhz += vm.CpuCores * MsrComputePhysics.GetRefCpuClockMhz(c.Tier) * 0.965f
                                    + (vm.GpuCores > 0 ? vm.GpuCores * MsrComputePhysics.GetRefGpuClockMhz(c.Tier) * 0.965f : 0f);
                            }
                        }
                        continue;
                    }

                    if (vm.HostComputeRefId != 0L)
                    {
                        bool onActiveGroupHost = _hostSlotByRefId.ContainsKey(vm.HostComputeRefId) &&
                                                 _hostGroupByRefId.TryGetValue(vm.HostComputeRefId, out string curHostGrp) &&
                                                 string.Equals(curHostGrp, c.GroupName, StringComparison.OrdinalIgnoreCase);
                        if (!onActiveGroupHost)
                        {
                            if (MsrHypervisorContext.WorldLoadGraceRemainingSec > 0f)
                            {
                                vm.Status = MsrVmStatus.Offline;
                                MsrLivingVmSim.ZeroVmLiveTelemetry(vm);
                                vm.StatusNote = "Waiting for host boot...";
                                eval.OfflineVms++;
                                continue;
                            }

                            int totalHosts = net.TotalRegisteredComputeByGroup.TryGetValue(c.GroupName, out int tr) ? tr : 0;
                            int onlineActive = net.OnlineActiveComputeByGroup.TryGetValue(c.GroupName, out int oa) ? oa : 0;
                            int plannedMaint = net.PlannedMaintComputeByGroup.TryGetValue(c.GroupName, out int pm) ? pm : 0;
                            int quorumNeeded = (totalHosts / 2) + 1;
                            MsrVeClusterConfig haClusterCfg = MsrHypervisorContext.FindClusterConfig(net.ScopeId, c.GroupName);
                            MsrClusterHaPolicy haPol = haClusterCfg != null ? haClusterCfg.HaPolicy : MsrClusterHaPolicy.AutoQuorum;
                            bool haQuorumOk = totalHosts >= 3 && haPol == MsrClusterHaPolicy.AutoQuorum &&
                                              (onlineActive + plannedMaint) >= quorumNeeded && onlineActive >= 2;

                            if (totalHosts >= 2 && !haQuorumOk)
                            {
                                MsrHypervisorContext.HaDebounceByVmId.Remove(vm.VmId);
                                vm.Status = MsrVmStatus.Offline;
                                MsrLivingVmSim.ZeroVmLiveTelemetry(vm);
                                vm.StatusNote = totalHosts == 2
                                    ? "HA Quorum requires 3+ hosts - click Force Recover or restore host"
                                    : (haPol == MsrClusterHaPolicy.AutoQuorum
                                        ? "HA Quorum lost - restore hosts or click Force Recover"
                                        : "HA Failover Disabled - click Force Recover or restore host");
                                eval.OfflineVms++;
                                if (c.Mode == MsrWorkloadMode.BatchJob)
                                {
                                    MsrVmClass offCls = MsrContractGenerator.GetEffectiveVmClass(vm);
                                    if (offCls == MsrVmClass.Compute || offCls == MsrVmClass.Accelerator)
                                    {
                                        eval.OfflineWorkerDemandMhz += vm.CpuCores * MsrComputePhysics.GetRefCpuClockMhz(c.Tier) * 0.965f
                                            + (vm.GpuCores > 0 ? vm.GpuCores * MsrComputePhysics.GetRefGpuClockMhz(c.Tier) * 0.965f : 0f);
                                    }
                                }
                                continue;
                            }

                            if (haQuorumOk)
                            {
                                float deb = MsrHypervisorContext.HaDebounceByVmId.TryGetValue(vm.VmId, out float d) ? d : 0f;
                                if (vm.DirtyRecoveryRemainingSec <= 0.1f && deb + dt < 2.0f)
                                {
                                    MsrHypervisorContext.HaDebounceByVmId[vm.VmId] = deb + dt;
                                    vm.Status = MsrVmStatus.Offline;
                                    MsrLivingVmSim.ZeroVmLiveTelemetry(vm);
                                    vm.StatusNote = "Host lost - HA Quorum failover pending...";
                                    eval.OfflineVms++;
                                    continue;
                                }
                                MsrHypervisorContext.HaDebounceByVmId.Remove(vm.VmId);
                                bool wasPinned = vm.IsHostPinned;
                                vm.HostComputeRefId = 0L;
                                vm.IsHostPinned = false;
                                vm.Status = MsrVmStatus.Provisioning;
                                vm.LifecycleProgress = 0f;
                                vm.LifecycleDurationSec = vm.DirtyRecoveryRemainingSec > 0.1f ? vm.DirtyRecoveryRemainingSec : 5.0f;
                                vm.StatusNote = vm.DirtyRecoveryRemainingSec > 0.1f
                                    ? "fsck dirty-disk recovery..."
                                    : (wasPinned ? "[PIN: HA Failover] rebooting..." : "HA Failover rebooting...");
                                vm.DirtyRecoveryRemainingSec = 0f;
                            }
                        }
                        else
                        {
                            MsrHypervisorContext.HaDebounceByVmId.Remove(vm.VmId);
                            if (vm.DirtyRecoveryRemainingSec > 0.1f)
                            {
                                vm.Status = MsrVmStatus.Provisioning;
                                vm.LifecycleProgress = 0f;
                                vm.LifecycleDurationSec = vm.DirtyRecoveryRemainingSec;
                                vm.StatusNote = "fsck dirty-disk recovery...";
                                vm.DirtyRecoveryRemainingSec = 0f;
                            }
                        }
                    }
                    else if (vm.DirtyRecoveryRemainingSec > 0.1f)
                    {
                        vm.Status = MsrVmStatus.Provisioning;
                        vm.LifecycleProgress = 0f;
                        vm.LifecycleDurationSec = vm.DirtyRecoveryRemainingSec;
                        vm.StatusNote = "fsck dirty-disk recovery...";
                        vm.DirtyRecoveryRemainingSec = 0f;
                    }

                    prep.EligibleVms.Add(vm);
                    vmEstMhzByVm[vm] = MsrContractGenerator.EstimateVmBaselineMhz(c.Tier, c.Path, vm.Name, vm.CpuCores, c.DiurnalProfile);
                    vmTierByVm[vm] = c.Tier;
                    if (!eligibleByGroup.TryGetValue(c.GroupName, out var grpVmList))
                    {
                        grpVmList = RentScratchVmList();
                        eligibleByGroup[c.GroupName] = grpVmList;
                    }
                    grpVmList.Add(vm);
                }

                prepStates.Add(prep);
            }

            // Pass 1B: O(1) Persistent Host Bindings Fast Path -> Fallback Strict Single-Host Bin-Packing!
            var placedHostByVm = _placedHostByVm;
            placedHostByVm.Clear();
            foreach (var kv in eligibleByGroup)
            {
                string grpName = kv.Key;
                List<MsrVmInstance> grpVms = kv.Value;
                if (!net.ComputeByGroup.TryGetValue(grpName, out var hosts) || hosts == null || hosts.Count == 0)
                    continue;

                // Try O(1) fast path: verify all VMs already map to valid online in-group hosts with free headroom
                _fastPathCommittedScratch.Clear();
                bool fastPathOk = true;
                for (int i = 0; i < grpVms.Count; i++)
                {
                    MsrVmInstance vm = grpVms[i];
                    long hid = vm.HostComputeRefId;
                    if (hid == 0L ||
                        !_hostSlotByRefId.TryGetValue(hid, out var slot) ||
                        !_hostGroupByRefId.TryGetValue(hid, out string hGrp) ||
                        !string.Equals(hGrp, grpName, StringComparison.OrdinalIgnoreCase) ||
                        slot.FreeCpu < vm.CpuCores || slot.FreeRam < vm.RamGb ||
                        slot.FreeGpuCores < vm.GpuCores || slot.FreeGpuVram < vm.GpuVramGb)
                    {
                        fastPathOk = false;
                        break;
                    }
                    slot.FreeCpu -= vm.CpuCores;
                    slot.FreeRam -= vm.RamGb;
                    slot.FreeGpuCores -= vm.GpuCores;
                    slot.FreeGpuVram -= vm.GpuVramGb;
                    _fastPathCommittedScratch.Add(vm);
                }

                if (fastPathOk)
                {
                    for (int i = 0; i < _fastPathCommittedScratch.Count; i++)
                    {
                        MsrVmInstance vm = _fastPathCommittedScratch[i];
                        MsrComputeHostSlot slot = _hostSlotByRefId[vm.HostComputeRefId];
                        slot.AssignedVmCount++;
                        placedHostByVm[vm] = slot;
                    }
                    _fastPathCommittedScratch.Clear();
                    continue;
                }

                // Roll back partial O(1) tentatives and invoke strict packer for non-offline-pinned VMs
                for (int i = 0; i < _fastPathCommittedScratch.Count; i++)
                {
                    MsrVmInstance vm = _fastPathCommittedScratch[i];
                    MsrComputeHostSlot slot = _hostSlotByRefId[vm.HostComputeRefId];
                    slot.FreeCpu += vm.CpuCores;
                    slot.FreeRam += vm.RamGb;
                    slot.FreeGpuCores += vm.GpuCores;
                    slot.FreeGpuVram += vm.GpuVramGb;
                }
                _fastPathCommittedScratch.Clear();

                _groupPackSubsetScratch.Clear();
                for (int i = 0; i < grpVms.Count; i++)
                {
                    MsrVmInstance vm = grpVms[i];
                    if (vm.IsHostPinned && vm.HostComputeRefId != 0L &&
                        (!_hostGroupByRefId.TryGetValue(vm.HostComputeRefId, out string pinGrp) ||
                         !string.Equals(pinGrp, grpName, StringComparison.OrdinalIgnoreCase)))
                    {
                        _offlinePinnedVmsScratch.Add(vm);
                        continue;
                    }
                    _groupPackSubsetScratch.Add(vm);
                }

                if (_groupPackSubsetScratch.Count > 0)
                {
                    MsrPlacementPolicy policy = MsrHypervisorContext.GetGroupPlacementPolicy(net.ScopeId, grpName);
                    MsrVmPlacementScheduler.PlaceGroupVmsStrict(hosts, _groupPackSubsetScratch, vmEstMhzByVm, policy, placedHostByVm, vmTierByVm);
                }
            }

            // Pass 1C: Finalize per-contract VM host mappings, staggered cloning, tier-anchored clock scaling & ceiling clip!
            var placedContracts = _placedContractsScratch;
            placedContracts.Clear();
            double simTimeSec = MsrHypervisorContext.SimClockSeconds;
            for (int pi = 0; pi < prepStates.Count; pi++)
            {
                ContractPrepState prep = prepStates[pi];
                MsrActiveContract c = prep.Contract;
                PlacedContractEval eval = prep.Eval;
                eval.PinOk = prep.PinOk;
                eval.BlackBoxOk = prep.BlackBoxOk;
                eval.StorageOk = prep.StorageOk;
                var hosts = prep.Hosts;
                float contractTickReadIo = 0f;
                float contractTickWriteIo = 0f;
                float contractTickWrittenGb = 0f;

                for (int vi = 0; vi < prep.EligibleVms.Count; vi++)
                {
                    MsrVmInstance vm = prep.EligibleVms[vi];
                    bool wasProvisioning = vm.Status == MsrVmStatus.Provisioning;

                    if (!placedHostByVm.TryGetValue(vm, out MsrComputeHostSlot chosen) || chosen == null)
                    {
                        vm.Status = MsrVmStatus.Offline;
                        MsrLivingVmSim.ZeroVmLiveTelemetry(vm);
                        if (_offlinePinnedVmsScratch.Contains(vm))
                        {
                            vm.StatusNote = "Pinned host offline — power host or unpin";
                        }
                        else if (vm.IsHostPinned && vm.HostComputeRefId != 0L)
                        {
                            vm.StatusNote = "Pinned host lacks room — upgrade host or unpin";
                        }
                        else
                        {
                            vm.HostComputeRefId = 0L;
                            vm.HostComputeName = string.Empty;
                            vm.HostRackName = string.Empty;
                            vm.StatusNote = MsrVmPlacementScheduler.DescribeHostPlacementShortfall(hosts, vm);
                        }
                        eval.OfflineVms++;
                        if (c.Mode == MsrWorkloadMode.BatchJob)
                        {
                            MsrVmClass offCls = MsrContractGenerator.GetEffectiveVmClass(vm);
                            if (offCls == MsrVmClass.Compute || offCls == MsrVmClass.Accelerator)
                            {
                                eval.OfflineWorkerDemandMhz += vm.CpuCores * MsrComputePhysics.GetRefCpuClockMhz(c.Tier) * 0.965f
                                    + (vm.GpuCores > 0 ? vm.GpuCores * MsrComputePhysics.GetRefGpuClockMhz(c.Tier) * 0.965f : 0f);
                            }
                        }
                        continue;
                    }

                    // Record strict 1:1 physical host mapping for Console UI & multiplayer sync
                    vm.HostComputeRefId = chosen.Host.HostRefId;
                    vm.HostComputeName = chosen.HostDisplayName ?? "2U Compute Server";
                    vm.HostRackName = chosen.RackDisplayName ?? "12U Server Rack";
                    if (!MsrHypervisorContext.VmsByHostRefId.TryGetValue(vm.HostComputeRefId, out var hostVmList))
                    {
                        hostVmList = MsrHypervisorContext.RentVmHostList();
                        MsrHypervisorContext.VmsByHostRefId[vm.HostComputeRefId] = hostVmList;
                    }
                    hostVmList.Add(vm);
                    MsrHypervisorContext.HostedLiveCustVmsByRefId[vm.HostComputeRefId] =
                        (MsrHypervisorContext.HostedLiveCustVmsByRefId.TryGetValue(vm.HostComputeRefId, out int cvCnt) ? cvCnt : 0) + 1;

                    // Staggered SAN template cloning & OS boot before entering active Running state!
                    if (wasProvisioning)
                    {
                        bool isFsck = vm.StatusNote != null && vm.StatusNote.StartsWith("fsck", StringComparison.OrdinalIgnoreCase);
                        bool isHaBoot = vm.StatusNote != null && vm.StatusNote.StartsWith("[PIN: HA", StringComparison.OrdinalIgnoreCase);
                        bool canAdvance = isFsck || isHaBoot || vm.LifecycleProgress > 0.001f;
                        if (!canAdvance && prep.ActiveContractClones < prep.MaxContractClones)
                        {
                            canAdvance = true;
                            prep.ActiveContractClones++;
                        }

                        if (canAdvance)
                        {
                            float dur = vm.LifecycleDurationSec > 0.5f ? vm.LifecycleDurationSec : MsrHypervisorContext.ComputeContractCloneSeconds(c);
                            float rateMult = (isFsck || isHaBoot) ? 1f : prep.CloneSpeedMult;
                            vm.LifecycleProgress = Mathf.Clamp01(vm.LifecycleProgress + (dt * rateMult) / dur);

                            if (vm.LifecycleProgress < 0.999f)
                            {
                                vm.Status = MsrVmStatus.Provisioning;
                                vm.StatusNote = isFsck
                                    ? $"fsck dirty-disk recovery {vm.LifecycleProgress * 100f:F0}%"
                                    : isHaBoot
                                        ? $"[PIN: HA Failover] booting {vm.LifecycleProgress * 100f:F0}%"
                                        : vm.LifecycleProgress < 0.75f
                                            ? $"Cloning template {vm.LifecycleProgress / 0.75f * 100f:F0}%"
                                            : $"Booting OS {(vm.LifecycleProgress - 0.75f) / 0.25f * 100f:F0}%";
                                vm.DemandCpuMhz = MsrContractGenerator.EvaluateVmDemandMhz(c, vm, simTimeSec, out float pDuty, eval.DiurnalMult);
                                vm.LiveCpuDuty = pDuty;
                                float pPerf = Mathf.Clamp01(chosen.PerformanceScale);
                                vm.LiveCpuMhz = Math.Min(vm.DemandCpuMhz, vm.CpuCores * chosen.Cap.AvgCpuClockGhz * 1000f * pPerf);
                                vm.HostRunnableCpuMhz = vm.LiveCpuMhz;
                                vm.ContentionPct = 0f;
                                vm.DemandGpuMhz = MsrLivingVmSim.EvaluateVmGpuDemand(
                                    c, vm, simTimeSec, eval.DiurnalMult, out vm.LiveGpuDuty, out vm.GpuLoadProfile);
                                vm.LiveGpuMhz = vm.GpuCores > 0
                                    ? Math.Min(vm.DemandGpuMhz, vm.GpuCores * chosen.Cap.AvgGpuClockGhz * 1000f * pPerf)
                                    : 0f;
                                vm.HostRunnableGpuMhz = vm.LiveGpuMhz;
                                vm.EffectiveDelayMs = 0f;
                                vm.CpuClockOverrunMs = 0f;
                                vm.GpuClockOverrunMs = 0f;
                                vm.IsCpuClockCapped = false;
                                vm.IsGpuClockCapped = false;
                                MsrVmClass pCls = MsrContractGenerator.GetEffectiveVmClass(vm);
                                vm.LiveRamGb = MsrLivingVmSim.EvaluateLiveRamGb(c, vm, pCls, simTimeSec, pDuty, eval.DiurnalMult, dt);
                                if (!isFsck && !isHaBoot)
                                {
                                    // Template cloning writes new VM disk image onto SAN
                                    if (vm.LiveStorageIoGbps < 0.65f)
                                    {
                                        vm.LiveStorageReadGBps = Math.Max(vm.LiveStorageReadGBps, 0.10f);
                                        vm.LiveStorageWriteGBps = Math.Max(vm.LiveStorageWriteGBps, 0.55f);
                                        vm.LiveStorageIoGbps = vm.LiveStorageReadGBps + vm.LiveStorageWriteGBps;
                                    }
                                    else
                                    {
                                        float totClone = vm.LiveStorageIoGbps;
                                        vm.LiveStorageReadGBps = totClone * 0.15f;
                                        vm.LiveStorageWriteGBps = totClone * 0.85f;
                                    }
                                }
                                else if (vm.LiveStorageIoGbps < 0.65f)
                                {
                                    vm.LiveStorageReadGBps = Math.Max(vm.LiveStorageReadGBps, 0.45f);
                                    vm.LiveStorageWriteGBps = Math.Max(vm.LiveStorageWriteGBps, 0.20f);
                                    vm.LiveStorageIoGbps = vm.LiveStorageReadGBps + vm.LiveStorageWriteGBps;
                                }
                                MsrLivingVmSim.EvaluateVmNetworkTraffic(c, vm, pCls, simTimeSec, pDuty, prep.WanScale, eval.DiurnalMult);
                                vm.LiveLanGbps = Mathf.Max(vm.LiveLanGbps, 0.65f * 8f);
                                contractTickReadIo += vm.LiveStorageReadGBps;
                                contractTickWriteIo += vm.LiveStorageWriteGBps;
                                contractTickWrittenGb += vm.LiveStorageWriteGBps * dt;
                                net.ActiveLanTrafficGBps += vm.LiveLanGbps / 8f;
                                chosen.AllocatedCustomerVcpu += vm.CpuCores;
                                chosen.AllocatedCustomerVgpu += vm.GpuCores;
                                chosen.UsedCpuMhz += vm.LiveCpuMhz;
                                chosen.DeliveredCpuMhz += vm.LiveCpuMhz;
                                chosen.UsedGpuMhz += vm.LiveGpuMhz;
                                chosen.DeliveredGpuMhz += vm.LiveGpuMhz;
                                chosen.LiveRamGb += vm.LiveRamGb;
                                if (groupDemandCpuMhz.ContainsKey(c.GroupName))
                                    groupDemandCpuMhz[c.GroupName] += vm.DemandCpuMhz;
                                eval.ProvisioningVms++;
                                continue;
                            }
                            vm.LifecycleProgress = 1f;
                            vm.Status = MsrVmStatus.Running;
                        }
                        else
                        {
                            vm.Status = MsrVmStatus.Provisioning;
                            vm.StatusNote = "Queued (cloning template)";
                            MsrLivingVmSim.ZeroVmLiveTelemetry(vm);
                            eval.ProvisioningVms++;
                            continue;
                        }
                    }

                    if (vm.Status != MsrVmStatus.Running && vm.Status != MsrVmStatus.Migrating && vm.Status != MsrVmStatus.Degraded)
                        vm.Status = MsrVmStatus.Running;

                    MsrContractGenerator.EvaluateVmDemandMhz(c, vm, simTimeSec, out float opDuty, eval.DiurnalMult);
                    MsrLivingVmSim.EvaluateVmGpuDemand(c, vm, simTimeSec, eval.DiurnalMult, out float opGpuDuty, out vm.GpuLoadProfile);
                    vm.LiveCpuDuty = opDuty;
                    vm.LiveGpuDuty = opGpuDuty;

                    float hostCpuGhz = chosen.Cap.AvgCpuClockGhz;
                    float hostGpuGhz = chosen.Cap.AvgGpuClockGhz;
                    float hostPerf = Mathf.Clamp01(chosen.PerformanceScale);
                    float maxClipFrac = 0f;

                    if (c.Mode == MsrWorkloadMode.BatchJob)
                    {
                        MsrVmClass bCls = MsrContractGenerator.GetEffectiveVmClass(vm);
                        bool isWorker = bCls == MsrVmClass.Compute || bCls == MsrVmClass.Accelerator;
                        MsrBatchClockEval be = MsrComputePhysics.EvaluateBatchVmRunnable(
                            c.Tier, vm.CpuCores, vm.GpuCores, isWorker, opDuty, opGpuDuty, hostCpuGhz, hostGpuGhz, hostPerf);
                        vm.DemandCpuMhz = be.DemandCpuMhz;
                        vm.DemandGpuMhz = be.DemandGpuMhz;
                        vm.HostRunnableCpuMhz = be.HostRunnableCpuMhz;
                        vm.HostRunnableGpuMhz = be.HostRunnableGpuMhz;
                        vm.CpuClockOverrunMs = 0f;
                        vm.GpuClockOverrunMs = 0f;
                        vm.IsCpuClockCapped = be.IsCpuClockCapped;
                        vm.IsGpuClockCapped = be.IsGpuClockCapped;
                        if (isWorker)
                            eval.BatchExpectedWorkerMhz += be.DemandCpuMhz + be.DemandGpuMhz;
                    }
                    else
                    {
                        MsrSlaClockEval ce = MsrComputePhysics.EvaluateSlaVmClockScaling(
                            c.Tier, vm.CpuCores, vm.GpuCores, opDuty, opGpuDuty, hostCpuGhz, hostGpuGhz, hostPerf);
                        vm.DemandCpuMhz = ce.DemandCpuMhz;
                        vm.DemandGpuMhz = ce.DemandGpuMhz;
                        vm.HostRunnableCpuMhz = ce.HostRunnableCpuMhz;
                        vm.HostRunnableGpuMhz = ce.HostRunnableGpuMhz;
                        vm.CpuClockOverrunMs = ce.CpuClockOverrunMs;
                        vm.GpuClockOverrunMs = ce.GpuClockOverrunMs;
                        vm.IsCpuClockCapped = ce.IsCpuClockCapped;
                        vm.IsGpuClockCapped = ce.IsGpuClockCapped;
                        maxClipFrac = Math.Max(ce.CpuClipFraction, ce.GpuClipFraction);
                    }

                    chosen.UsedCpuMhz += vm.HostRunnableCpuMhz;
                    chosen.UsedGpuMhz += vm.HostRunnableGpuMhz;
                    chosen.AllocatedCustomerVcpu += vm.CpuCores;
                    chosen.AllocatedCustomerVgpu += vm.GpuCores;

                    if (groupDemandCpuMhz.ContainsKey(c.GroupName))
                        groupDemandCpuMhz[c.GroupName] += vm.DemandCpuMhz;

                    if (hostCpuGhz > eval.BestHostClockGhz) eval.BestHostClockGhz = hostCpuGhz;
                    if (hostPerf < eval.WorstThermalPerf) eval.WorstThermalPerf = hostPerf;
                    if (chosen.Rack.Thermal.Status == MsrThermalStatus.Throttling) eval.AnyThrottling = true;

                    // Precompute active SAN I/O before Pass 1D Group SAN I/O Wait evaluation
                    MsrVmClass ioCls = MsrContractGenerator.GetEffectiveVmClass(vm);
                    float actIoDuty = Mathf.Max(vm.LiveCpuDuty, vm.LiveGpuDuty);
                    vm.LiveRamGb = MsrLivingVmSim.EvaluateLiveRamGb(c, vm, ioCls, simTimeSec, actIoDuty, eval.DiurnalMult, dt);
                    MsrLivingVmSim.EvaluateVmNetworkTraffic(c, vm, ioCls, simTimeSec, actIoDuty, prep.WanScale, eval.DiurnalMult);
                    contractTickReadIo += vm.LiveStorageReadGBps;
                    contractTickWriteIo += vm.LiveStorageWriteGBps;
                    if (!eval.SanFull && vm.LiveStorageWriteGBps > 0.0001f)
                        contractTickWrittenGb += vm.LiveStorageWriteGBps * dt;

                    PlacedVmEval ve = _vmEvalPool.Count > 0 ? _vmEvalPool.Pop() : new PlacedVmEval();
                    ve.Vm = vm;
                    ve.Host = chosen;
                    ve.HostPerf = hostPerf;
                    ve.HostThrottling = chosen.Rack.Thermal.Status == MsrThermalStatus.Throttling;
                    ve.MaxClipFraction = maxClipFrac;
                    eval.OperationalVms.Add(ve);
                }

                float contractTickIo = contractTickReadIo + contractTickWriteIo;
                if (contractTickIo > 0f)
                {
                    net.StorageActiveIoByGroup[c.GroupName] =
                        (net.StorageActiveIoByGroup.TryGetValue(c.GroupName, out float curOpIo) ? curOpIo : 0f) + contractTickIo;
                    MsrStorageVolumeReconciler.AddContractLiveReadWriteIoToExtents(c, net, contractTickReadIo, contractTickWriteIo, dt);
                }
                if (contractTickWrittenGb > 0f)
                    MsrDiskWearService.RecordContractWrittenGb(c, net, contractTickWrittenGb, dt);

                if (prep.FinishedShutdowns != null)
                {
                    for (int fi = 0; fi < prep.FinishedShutdowns.Count; fi++)
                        c.Vms.Remove(prep.FinishedShutdowns[fi]);
                }

                // Recompute exact contract-level R/W aggregates after ZeroVmLiveTelemetry ran on offline/parked/queued VMs
                float exactReadSum = c.LiveExtraStorageReadGBps;
                float exactWriteSum = c.LiveExtraStorageWriteGBps;
                for (int vi = 0; vi < c.Vms.Count; vi++)
                {
                    MsrVmInstance v = c.Vms[vi];
                    exactReadSum += v.LiveStorageReadGBps;
                    exactWriteSum += v.LiveStorageWriteGBps;
                }
                c.TotalLiveReadGBps = exactReadSum;
                c.TotalLiveWriteGBps = exactWriteSum;

                placedContracts.Add(eval);
            }

            // Pass 1D: Closed-Form O(H) Host Scheduling Delay & O(G) Group SAN I/O Wait
            float schedDelayMult = MsrResearchEngine.IsUnlocked(MsrResearchNodeId.SchedTuningT3) ? 0.80f : 1.0f;
            foreach (var kv in net.ComputeByGroup)
            {
                List<MsrComputeHostSlot> hlist = kv.Value;
                for (int i = 0; i < hlist.Count; i++)
                {
                    MsrComputeHostSlot h = hlist[i];
                    float perf = Mathf.Clamp01(h.PerformanceScale);
                    float effCpuCap = h.TotalCpuMhz * perf;
                    h.HostCpuDelayMs = MsrComputePhysics.EvaluateHostSchedulingDelayMs(
                        h.AllocatedCustomerVcpu, h.Cap.CpuCores, h.UsedCpuMhz, effCpuCap) * schedDelayMult;
                    h.CpuFairShare = (h.UsedCpuMhz > effCpuCap && h.UsedCpuMhz > 1f)
                        ? Mathf.Clamp01(effCpuCap / h.UsedCpuMhz)
                        : 1.0f;

                    float effGpuCap = h.TotalGpuMhz * perf;
                    h.HostGpuDelayMs = h.Cap.GpuCores > 0
                        ? MsrComputePhysics.EvaluateHostSchedulingDelayMs(
                            h.AllocatedCustomerVgpu, h.Cap.GpuCores, h.UsedGpuMhz, effGpuCap) * schedDelayMult
                        : 0f;
                    h.GpuFairShare = (h.UsedGpuMhz > effGpuCap && h.UsedGpuMhz > 1f)
                        ? Mathf.Clamp01(effGpuCap / h.UsedGpuMhz)
                        : 1.0f;
                }
            }

            foreach (string g in net.AllGroupNames)
            {
                float worstArrDelayMs = 0f;
                bool anyArrFound = false;
                if (net.StorageByGroup.TryGetValue(g, out var storList) && storList != null)
                {
                    for (int i = 0; i < storList.Count; i++)
                    {
                        if (!(storList[i] is MsrStorageServer srv)) continue;
                        MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(srv.ReferenceId);
                        if (arr == null) continue;
                        float fill01 = arr.UsableTb > 0.01f ? (arr.LiveUsedTb / arr.UsableTb) : 0f;
                        arr.ArraySanIoDelayMs = MsrStorageArrayMath.ComputeArraySanIoDelayMs(arr.LiveIoGbps, arr.EffectiveIoGbps, arr.IsSanFull, fill01);
                        float totalArrDelay = arr.ArraySanIoDelayMs + arr.SanReplicationDelayMs;
                        if (totalArrDelay > worstArrDelayMs) worstArrDelayMs = totalArrDelay;
                        anyArrFound = true;
                    }
                }
                float sanDelayMs = anyArrFound
                    ? worstArrDelayMs
                    : MsrComputePhysics.EvaluateGroupSanIoDelayMs(
                        net.StorageActiveIoByGroup.TryGetValue(g, out float sActIo) ? sActIo : 0f,
                        net.StorageIoByGroup.TryGetValue(g, out float sIoCap) ? sIoCap : 0f,
                        net.SanFullGroups.Contains(g));
                _groupSanIoDelayMs[g] = sanDelayMs;
                string skey = MsrHypervisorContext.MakeScopedGroupKey(net.ScopeId, g);
                if (!string.IsNullOrEmpty(skey))
                    MsrHypervisorContext.GroupSanIoDelayMsByKey[skey] = sanDelayMs;
            }

            // Pass 2: Apply O(H) Host Fair-Share Delivery + 4 Workload Archetype Delay/Throttle Personality + Checkpointed Batch!
            for (int pi = 0; pi < placedContracts.Count; pi++)
            {
                PlacedContractEval eval = placedContracts[pi];
                MsrActiveContract c = eval.Contract;
                MsrWorkloadArchetype archetype = c.Archetype;
                float sanDelayMs;
                if (c.VolumeExtents.Count > 0)
                {
                    MsrStorageVolumeReconciler.ComputeExtentListSanState(
                        c.VolumeExtents, net, c.GroupName, out _, out _, out _, out _, out sanDelayMs, out _);
                }
                else
                {
                    sanDelayMs = _groupSanIoDelayMs.TryGetValue(c.GroupName, out float sdm) ? sdm : 0f;
                }
                eval.ContractSanDelayMs = sanDelayMs;
                c.GroupSanIoDelayMs = sanDelayMs;
                c.WorstVmDelayMs = 0f;

                bool isHighStrict = c.StrictZeroThrottle || c.RequiresBlackBoxL2;
                float availMhz = groupTotalCpuMhz.TryGetValue(c.GroupName, out float am) ? am : 0f;
                float demandMhz = groupDemandCpuMhz.TryGetValue(c.GroupName, out float dm) ? dm : 0f;
                float demandPct = availMhz > 1f ? (demandMhz / availMhz) * 100f : 0f;

                // Stage B: Compute EWMA-smoothed SAN/HA-LAN iowait stall fraction BEFORE Batch speed & VM delivery!
                float worstVmIoWaitFrac = 0f;
                for (int vi = 0; vi < eval.OperationalVms.Count; vi++)
                {
                    MsrVmInstance vmW = eval.OperationalVms[vi].Vm;
                    MsrVmClass wCls = MsrContractGenerator.GetEffectiveVmClass(vmW);
                    vmW.LiveIoWaitFrac = MsrWorkloadDirector.StepVmIoWaitFrac(vmW.LiveIoWaitFrac, sanDelayMs, wCls, dt);
                    if (vmW.LiveIoWaitFrac > worstVmIoWaitFrac)
                        worstVmIoWaitFrac = vmW.LiveIoWaitFrac;
                }

                // Batch speed numerator evaluated from delivered MHz after Fair-Share, thermal scaling & SAN iowait stall
                float batchDeliveredWorkerMhz = 0f;
                if (c.Mode == MsrWorkloadMode.BatchJob)
                {
                    for (int vi = 0; vi < eval.OperationalVms.Count; vi++)
                    {
                        PlacedVmEval ve = eval.OperationalVms[vi];
                        MsrVmInstance vm = ve.Vm;
                        MsrVmClass vmCls = MsrContractGenerator.GetEffectiveVmClass(vm);
                        if (vmCls == MsrVmClass.Compute || vmCls == MsrVmClass.Accelerator)
                        {
                            float cShare = ve.Host != null ? ve.Host.CpuFairShare : 1f;
                            float gShare = ve.Host != null ? ve.Host.GpuFairShare : 1f;
                            float activeComputeScale = 1.0f - vm.LiveIoWaitFrac;
                            batchDeliveredWorkerMhz += (vm.HostRunnableCpuMhz * cShare + vm.HostRunnableGpuMhz * gShare) * activeComputeScale;
                        }
                    }
                }
                float batchDenom = eval.BatchExpectedWorkerMhz + eval.OfflineWorkerDemandMhz;
                float liveBatchSpeedRatio = c.Mode == MsrWorkloadMode.BatchJob
                    ? ((eval.SanFull || eval.NoLanSwitches || !eval.HasStorage) ? 0f : (batchDenom > 1f ? batchDeliveredWorkerMhz / batchDenom : 1f))
                    : 1f;
                c.LiveBatchSpeedRatio = liveBatchSpeedRatio;

                int runningVms = 0;
                int degradedVms = 0;
                int worstArchetypeSeverity = 0;
                bool anyClockCappedVm = false;
                bool anySevereClockCapVm = false;
                float worstHostDemandPct = demandPct;

                for (int vi = 0; vi < eval.OperationalVms.Count; vi++)
                {
                    PlacedVmEval ve = eval.OperationalVms[vi];
                    MsrVmInstance vm = ve.Vm;
                    MsrComputeHostSlot h = ve.Host;

                    // Single-Application Thermal Invariant: HostRunnable*Mhz & effCap both already include PerformanceScale
                    float hostCpuShare = h != null ? h.CpuFairShare : 1f;
                    float hostGpuShare = h != null ? h.GpuFairShare : 1f;
                    vm.ContentionPct = (1f - Math.Min(hostCpuShare, vm.GpuCores > 0 ? hostGpuShare : 1f)) * 100f;

                    float hCpuDelay = h != null ? h.HostCpuDelayMs : 0f;
                    float hGpuDelay = h != null ? h.HostGpuDelayMs : 0f;
                    float rfJitterMs = (net.WanFabric.RfJitterMs > 0.1f && c.TotalWanGbps > 0.01f &&
                        (archetype == MsrWorkloadArchetype.LatencyCritical || archetype == MsrWorkloadArchetype.InteractiveBurst))
                        ? net.WanFabric.RfJitterMs
                        : 0f;
                    long hostSwId = h?.Host != null ? net.Fabric.GetServerPrimarySwitchId(h.Host.HostRefId) : 0L;
                    float accessUplinkMs = net.Fabric.GetPrevAccessUplinkLatencyMs(hostSwId);
                    vm.EffectiveDelayMs = MsrComputePhysics.EvaluateVmEffectiveDelayMs(
                        archetype, hCpuDelay, hGpuDelay, vm.CpuClockOverrunMs, vm.GpuClockOverrunMs, vm.GpuCores, sanDelayMs)
                        + rfJitterMs + eval.AddedNetworkDelayMs + accessUplinkMs;
                    if (vm.EffectiveDelayMs > c.WorstVmDelayMs)
                        c.WorstVmDelayMs = vm.EffectiveDelayMs;

                    // Guard 2: coordinate SAN iowait with InteractiveBurst traffic drop via shared pure-C# helper (no double penalty!)
                    float computeScale = MsrWorkloadDirector.EvaluateComputeDeliveryScale(
                        archetype, vm.EffectiveDelayMs, vm.LiveIoWaitFrac, out float wanTrafficScale);
                    if (wanTrafficScale < 0.999f)
                        vm.LiveWanGbps *= wanTrafficScale;

                    vm.LiveCpuMhz = vm.HostRunnableCpuMhz * hostCpuShare * computeScale;
                    vm.LiveGpuMhz = vm.HostRunnableGpuMhz * hostGpuShare * computeScale;

                    if (h != null)
                    {
                        h.DeliveredCpuMhz += vm.LiveCpuMhz;
                        h.DeliveredGpuMhz += vm.LiveGpuMhz;
                        h.LiveRamGb += vm.LiveRamGb;
                        if (h.TotalCpuMhz > 1f)
                        {
                            float hPct = (h.UsedCpuMhz / h.TotalCpuMhz) * 100f;
                            if (hPct > worstHostDemandPct) worstHostDemandPct = hPct;
                        }
                    }
                    net.ActiveWanTrafficGBps += vm.LiveWanGbps / 8f;
                    net.ActiveLanTrafficGBps += vm.LiveLanGbps / 8f;

                    // Layer 3-5 Live Traffic Accounting:
                    // Feed pre-firewall offered WAN demand (DemandWanGbps * PreFirewallWanScale) into firewall
                    // inspection physics to prevent 0.5 s throttle <-> unthrottle square-wave oscillation, while
                    // actual delivered WAN (LiveWanGbps) drives Access Switch uplinks and site WAN telemetry.
                    float offeredFwWanGbps = vm.DemandWanGbps * eval.PreFirewallWanScale;
                    if (offeredFwWanGbps > 0.001f)
                    {
                        bool isEnc = c.RequiresBlackBoxL2 || c.RequiresPinFirewall;
                        if (c.DedicatedFirewallRefId != 0L)
                            net.Fabric.RecordDedicatedFirewallTraffic(c.DedicatedFirewallRefId, offeredFwWanGbps, isEnc);
                        else
                        {
                            net.Fabric.NorthSouthSharedWanGbps += offeredFwWanGbps;
                            if (isEnc) net.Fabric.NorthSouthSharedEncryptedGbps += offeredFwWanGbps;
                        }
                    }
                    if (vm.LiveWanGbps > 0.001f && hostSwId != 0L)
                        net.Fabric.RecordAccessSwitchUplinkTraffic(hostSwId, vm.LiveWanGbps);

                    // Same-switch Compute <-> Storage stays local (0 Core load!); cross-switch SAN traverses Uplinks + Core.
                    // Distribute multi-extent striped traffic across all bound volume extents proportionally.
                    if (vm.LiveLanGbps > 0.001f)
                    {
                        int extCount = c.VolumeExtents.Count;
                        if (extCount <= 1)
                        {
                            long primaryStorId = extCount == 1 ? c.VolumeExtents[0].StorageRefId : 0L;
                            long storSwId = primaryStorId != 0L ? net.Fabric.GetServerPrimarySwitchId(primaryStorId) : 0L;
                            bool sameSwitch = hostSwId != 0L && storSwId != 0L && hostSwId == storSwId;
                            if (!sameSwitch)
                            {
                                net.Fabric.CrossSwitchLanGbps += vm.LiveLanGbps;
                                if (hostSwId != 0L) net.Fabric.RecordAccessSwitchUplinkTraffic(hostSwId, vm.LiveLanGbps);
                                if (storSwId != 0L) net.Fabric.RecordAccessSwitchUplinkTraffic(storSwId, vm.LiveLanGbps);
                            }
                        }
                        else
                        {
                            float totalExtWeight = 0f;
                            for (int ei = 0; ei < extCount; ei++)
                                totalExtWeight += Math.Max(0f, c.VolumeExtents[ei].ShareWeight);
                            for (int ei = 0; ei < extCount; ei++)
                            {
                                float share = totalExtWeight > 0.001f
                                    ? (Math.Max(0f, c.VolumeExtents[ei].ShareWeight) / totalExtWeight)
                                    : (1f / extCount);
                                float extLanGbps = vm.LiveLanGbps * share;
                                if (extLanGbps <= 0.0005f) continue;
                                long storSwId = net.Fabric.GetServerPrimarySwitchId(c.VolumeExtents[ei].StorageRefId);
                                bool sameSwitch = hostSwId != 0L && storSwId != 0L && hostSwId == storSwId;
                                if (!sameSwitch)
                                {
                                    net.Fabric.CrossSwitchLanGbps += extLanGbps;
                                    if (hostSwId != 0L) net.Fabric.RecordAccessSwitchUplinkTraffic(hostSwId, extLanGbps);
                                    if (storSwId != 0L) net.Fabric.RecordAccessSwitchUplinkTraffic(storSwId, extLanGbps);
                                }
                            }
                        }
                    }

                    MsrVmClass vmCls = MsrContractGenerator.GetEffectiveVmClass(vm);
                    bool isWorker = vmCls == MsrVmClass.Compute || vmCls == MsrVmClass.Accelerator;
                    bool vmThermThrottled = ve.HostThrottling || ve.HostPerf < 0.995f;
                    MsrArchetypeHealthResult ah = MsrComputePhysics.ClassifyVmArchetypeHealth(
                        archetype, vm.EffectiveDelayMs, isHighStrict, vmThermThrottled,
                        vm.IsCpuClockCapped, vm.IsGpuClockCapped, ve.MaxClipFraction, eval.SanFull,
                        isWorker, liveBatchSpeedRatio);

                    if (vm.IsCpuClockCapped || vm.IsGpuClockCapped) anyClockCappedVm = true;

                    int netSev = (!eval.LanOk || !eval.WanTierOk || !eval.WanBwOk || eval.DedicatedFwFault || eval.VlanInternalBlocked || eval.VlanIsolationViolation || eval.SanFull || (isHighStrict && (vmThermThrottled || eval.PartialLanOversubscribed || eval.FirewallInspectSaturated)))
                        ? 2
                        : ((eval.PartialLanOversubscribed || eval.FirewallInspectSaturated || eval.VlanQosThrottled || (archetype != MsrWorkloadArchetype.LatencyCritical && ve.HostPerf < 0.995f)) ? 1 : 0);
                    int vmSev = Math.Max(ah.Severity, netSev);
                    if (vmSev == 2 && ah.IsClockBottleneck) anySevereClockCapVm = true;
                    if (vmSev > worstArchetypeSeverity) worstArchetypeSeverity = vmSev;

                    if (c.Phase == MsrContractPhase.Migrating && vmSev == 0)
                    {
                        vm.Status = MsrVmStatus.Migrating;
                        vm._cachedRunNoteCpuPct = -1;
                        vm.StatusNote = h != null && h.IsDraining
                            ? "vMotion evacuating (Maintenance)..."
                            : (c.MigratingToScopeId != 0L ? $"Tunnel migrating -> {c.MigratingToGroup}" : $"Migrating -> {c.MigratingToGroup}");
                        runningVms++;
                    }
                    else if (vmSev > 0)
                    {
                        vm.Status = MsrVmStatus.Degraded;
                        vm._cachedRunNoteCpuPct = -1;
                        string clkTag = (vm.IsCpuClockCapped || vm.IsGpuClockCapped) ? "CLOCK CAP" : string.Empty;
                        vm.StatusNote = eval.SanFull ? (vm.CompactionBurstRemainingSec > 0f ? "SAN FULL — compacting vDisk" : "SAN FULL — writes stalled")
                                      : eval.VlanIsolationViolation ? $"VLAN {c.VlanId} Isolation Breach!"
                                      : eval.VlanInternalBlocked ? $"VLAN {c.VlanId} Internal/SAN-Only"
                                      : eval.CoreRequiredMissing ? "CORE SWITCH REQUIRED (2+ Access/FW)"
                                      : eval.CoreTrunkShortfall ? "Core Switch trunk ports full"
                                      : eval.DedicatedFwFault ? eval.DedicatedFwFaultNote
                                      : eval.NoLanSwitches ? "No LAN Switch installed"
                                      : !eval.WanTierOk ? $"Needs T{c.MinWanTier}+ WAN"
                                      : eval.FirewallInspectSaturated ? "Firewall inspection saturated!"
                                      : !eval.WanBwOk ? "WAN saturated"
                                      : eval.VlanQosThrottled ? $"VLAN {c.VlanId} QoS cap ({eval.VlanQosCapPct}%)"
                                      : (isHighStrict && vmThermThrottled) ? "Strict SLA: host throttled!"
                                      : ve.HostPerf < 0.65f ? "Severe thermal throttle (<65%)"
                                      : (isHighStrict && eval.PartialLanOversubscribed) ? "Strict SLA: LAN over-subscribed!"
                                      : !string.IsNullOrEmpty(clkTag) ? $"{clkTag} ({vm.EffectiveDelayMs:F0} ms delay)"
                                      : (vm.EffectiveDelayMs > 0.5f ? $"Delay {vm.EffectiveDelayMs:F0} ms ({archetype})" : (archetype == MsrWorkloadArchetype.ThroughputBatch ? $"Batch slow ({liveBatchSpeedRatio:F2}x)" : "Degraded"));
                        degradedVms++;
                    }
                    else
                    {
                        vm.Status = MsrVmStatus.Running;
                        if (h != null && h.IsDraining)
                        {
                            vm._cachedRunNoteCpuPct = -1;
                            bool peerFits = CanHostFitOnAnyActivePeer(net, c.GroupName, h.Host.HostRefId, vm);
                            vm.StatusNote = peerFits ? "vMotion evacuating (Maintenance)..." : "Graceful Maintenance shutdown...";
                        }
                        else
                        {
                            bool isGpu = vm.GpuCores > 0;
                            float dispMhz = isGpu ? (vm.LiveCpuMhz + vm.LiveGpuMhz) : vm.LiveCpuMhz;
                            int freqBucket = ComputeFreqDisplayBucket(dispMhz);
                            int cpuPct = Mathf.RoundToInt(vm.LiveCpuDuty * 100f);
                            int gpuPct = isGpu ? Mathf.RoundToInt(vm.LiveGpuDuty * 100f) : 0;

                            if (vm._cachedRunNoteCpuPct != cpuPct ||
                                vm._cachedRunNoteGpuPct != gpuPct ||
                                vm._cachedRunNoteFreqBucket != freqBucket ||
                                vm._cachedRunNoteIsGpu != isGpu ||
                                string.IsNullOrEmpty(vm.StatusNote))
                            {
                                vm.StatusNote = isGpu
                                    ? $"{MsrHardwareSpecs.FormatCpuFreqMhz(dispMhz)} ({vm.LiveCpuDuty * 100f:F0}% CPU · {vm.LiveGpuDuty * 100f:F0}% GPU)"
                                    : $"{MsrHardwareSpecs.FormatCpuFreqMhz(dispMhz)} ({vm.LiveCpuDuty * 100f:F0}% busy)";
                                vm._cachedRunNoteIsGpu = isGpu;
                                vm._cachedRunNoteFreqBucket = freqBucket;
                                vm._cachedRunNoteCpuPct = cpuPct;
                                vm._cachedRunNoteGpuPct = gpuPct;
                            }
                        }
                        runningVms++;
                    }
                }

                if (toRemove.Contains(c)) continue;

                // Stage 2 Offboarding: once Notice Period is over AND WAN export is 100%, finish draining VMs!
                if (c.Phase == MsrContractPhase.Terminating && !c.IsInOffboardNotice)
                {
                    c.IsDedicatedFloorBreached = false;
                    c.SlaFaultSeverity = MsrSlaFaultSeverity.Nominal;
                    c.LiveRateCrHr = 0f;
                    if (c.TransferDoneGb >= c.TransferTotalGb - 0.001f)
                    {
                        for (int vi = 0; vi < c.Vms.Count; vi++)
                        {
                            if (c.Vms[vi].Status != MsrVmStatus.ShuttingDown)
                            {
                                c.Vms[vi].Status = MsrVmStatus.ShuttingDown;
                                c.Vms[vi].LifecycleProgress = 0f;
                                c.Vms[vi].LifecycleDurationSec = 3.0f;
                                c.Vms[vi].StatusNote = "Offboarding off-world 0%";
                            }
                        }
                        if (c.Vms.Count == 0)
                        {
                            if (c.EarlyBreakPenaltyApplied)
                            {
                                c.Phase = MsrContractPhase.Completed;
                                if (c.SlaHealth >= MsrHypervisorEngine.SlaPayoutMinHealth)
                                {
                                    MsrContractBillingService.RecordHistory(
                                        c, succeeded: false, repDelta: 0, "Early-break WAN offboarding completed (no extra fine)");
                                }
                                else
                                {
                                    float prorate = MsrContractBillingService.ComputeUnhealthyOffboardScale(c.SlaHealth) * 0.5f;
                                    MsrContractBillingService.ApplyContractBreachPenalty(
                                        c, prorate, $"Offboarded while breaching SLA ({c.SlaHealth:F0}%)", out _, out _, out _, out _);
                                }
                            }
                            else if (c.SlaHealth >= MsrHypervisorEngine.SlaPayoutMinHealth)
                            {
                                c.Phase = MsrContractPhase.Completed;
                                MsrContractBillingService.RecordHistory(
                                    c, succeeded: true, repDelta: 0, "Gracefully offboarded after notice period (0 Cr fine)");
                            }
                            else
                            {
                                float prorate = MsrContractBillingService.ComputeUnhealthyOffboardScale(c.SlaHealth);
                                MsrContractBillingService.ApplyContractBreachPenalty(
                                    c, prorate, $"Offboarded while breaching SLA ({c.SlaHealth:F0}%)", out _, out _, out _, out _);
                            }
                            toRemove.Add(c);
                        }
                    }
                    continue;
                }

                // Live Dedicated Group Minimum Hardware Floor verification
                string dedicatedFloorShortfall = c.IsDedicatedGroup ? CheckLiveDedicatedFloor(net, c) : string.Empty;
                bool dedicatedFloorBreached = !string.IsNullOrEmpty(dedicatedFloorShortfall);
                c.IsDedicatedFloorBreached = dedicatedFloorBreached;

                // Archetype-driven Stage 4 SLA fault severity:
                bool anyThrottling = eval.AnyThrottling || eval.WorstThermalPerf < 0.995f;
                bool wanBad = !eval.WanTierOk || !eval.WanBwOk;
                bool isSevere = eval.OfflineVms > 0 ||
                                dedicatedFloorBreached ||
                                eval.SanFull ||
                                eval.NoLanSwitches ||
                                eval.CoreRequiredMissing ||
                                eval.CoreTrunkShortfall ||
                                eval.DedicatedFwFault ||
                                eval.VlanIsolationViolation ||
                                wanBad ||
                                eval.WorstThermalPerf < 0.65f ||
                                worstArchetypeSeverity >= 2 ||
                                (isHighStrict && (anyThrottling || eval.PartialLanOversubscribed || eval.FirewallInspectSaturated || anyClockCappedVm));
                bool isMild = !isSevere && (eval.MaintenanceParkedVms > 0 || (!isHighStrict &&
                              (worstArchetypeSeverity == 1 || anyThrottling || eval.PartialLanOversubscribed || eval.FirewallInspectSaturated || anyClockCappedVm || eval.VlanQosThrottled)));

                c.SlaFaultSeverity = isSevere ? MsrSlaFaultSeverity.SevereFault
                                   : isMild ? MsrSlaFaultSeverity.MildTrouble
                                   : MsrSlaFaultSeverity.Nominal;

                int activeCount = runningVms + degradedVms;
                int totalOperational = Math.Max(1, activeCount + eval.OfflineVms + eval.ProvisioningVms);
                bool inNotice = c.IsInOffboardNotice;
                string statusSuffix = c.Mode != MsrWorkloadMode.SlaContinuous ? string.Empty
                                    : isSevere ? " — payout suspended"
                                    : isMild ? (c.SlaHealth < MsrHypervisorEngine.SlaPayoutMinHealth
                                        ? $" — recovering ({c.SlaHealth:F0}% < {MsrHypervisorEngine.SlaPayoutMinHealth:F0}% paused)"
                                        : " — partial SLA (85% floor)")
                                    : string.Empty;

                if (eval.OfflineVms == 0 && eval.MaintenanceParkedVms > 0)
                {
                    c.HealthNote = c.Mode == MsrWorkloadMode.BatchJob
                        ? "Paused in Maintenance (0% rollback - swap parts & Exit Maintenance)"
                        : "Paused in Maintenance (swap parts & Exit Maintenance)";
                }
                else if (eval.OfflineVms > 0)
                {
                    c.HealthNote = c.ReplicaFailoverCutoverRemainingSec > 0.01f
                        ? $"[ZFS Failover] Remounting Replica ({c.ReplicaFailoverCutoverRemainingSec:F1}s RTO)..."
                        : c.AwaitingReplicaFailover
                            ? $"AWAITING REPLICA FAILOVER — Click Failover to Replica (~4s) or Restore Primary{statusSuffix}"
                            : eval.VolumeNeedsResync
                                ? $"VOLUME DATA LOST — Replace dead SSDs & Resync from WAN{statusSuffix}"
                                : eval.VolumeOfflineUnreachable
                                    ? $"Storage Server unreachable — restore power / Data Cable{statusSuffix}"
                                    : eval.BridgedAirGapBroken
                                        ? $"Air-gap broken (bridged wireless/unsecured firewall){statusSuffix}"
                                        : dedicatedFloorBreached
                                            ? $"DEDICATED FLOOR BREACH: {dedicatedFloorShortfall} ({eval.OfflineVms} VM offline){statusSuffix}"
                                            : $"{eval.OfflineVms}/{totalOperational} VM(s) OFFLINE — check Group hardware/power!{statusSuffix}";
                }
                else if (dedicatedFloorBreached)
                {
                    c.HealthNote = $"DEDICATED FLOOR BREACH: {dedicatedFloorShortfall}{statusSuffix}";
                }
                else if (eval.SanFull)
                {
                    float physTb = net.StorageTbByGroup.TryGetValue(c.GroupName, out float pt) ? pt : 0f;
                    float liveCustTb = net.StorageLiveTbByGroup.TryGetValue(c.GroupName, out float lt) ? lt : 0f;
                    float rdTb = MsrResearchEngine.GetGroupRdStorageUsedTb(net.ScopeId, c.GroupName);
                    c.HealthNote = $"SAN FULL: Group '{c.GroupName}' at {MsrHardwareSpecs.FormatStorageTb(liveCustTb + rdTb)} / {MsrHardwareSpecs.FormatStorageTb(physTb)} physical SSD — compacting / add SSDs or evacuate!{statusSuffix}";
                }
                else if (degradedVms > 0)
                {
                    string reason = eval.VlanIsolationViolation
                        ? $"VLAN COMPLIANCE FAULT: VLAN {c.VlanId} is not an exclusive Isolated VLAN (migrate to Isolated VLAN)"
                        : eval.VlanInternalBlocked
                        ? $"SEVERE FAULT: VLAN {c.VlanId} is Internal/SAN-Only (no WAN route)"
                        : eval.CoreRequiredMissing
                        ? "SEVERE FAULT: Scale-out network requires a 2U Core Switch!"
                        : eval.CoreTrunkShortfall
                        ? "SEVERE FAULT: 2U Core Switch trunk ports oversubscribed!"
                        : eval.DedicatedFwFault
                        ? $"SEVERE FAULT: {eval.DedicatedFwFaultNote}"
                        : eval.NoLanSwitches
                        ? "SEVERE FAULT: No LAN Switch installed on network!"
                        : !eval.WanTierOk
                            ? $"SEVERE FAULT: Requires T{c.MinWanTier}+ WAN Uplink!"
                            : eval.FirewallInspectSaturated
                                ? "Firewall crypto inspection throughput saturated (upgrade Firewall modules)!"
                                : !eval.WanBwOk
                                    ? "SEVERE FAULT: Network WAN bandwidth saturated!"
                                : eval.VlanQosThrottled
                                    ? $"VLAN QoS cap ({eval.VlanQosCapPct}%) throttling WAN"
                                    : eval.WorstThermalPerf < 0.65f
                                    ? "SEVERE FAULT: Rack severely overheating (<65% clock)!"
                                    : (isHighStrict && anyThrottling)
                                        ? "STRICT SLA BREACH: Rack thermally throttling!"
                                        : (isHighStrict && eval.PartialLanOversubscribed)
                                            ? "STRICT SLA BREACH: LAN switch over-subscribed!"
                                            : (anySevereClockCapVm || (isHighStrict && anyClockCappedVm))
                                                ? $"CLOCK CAP BREACH: Upgrade T{c.Tier}+ silicon!"
                                                : worstArchetypeSeverity >= 2
                                                    ? $"SEVERE DELAY FAULT: {c.WorstVmDelayMs:F0} ms ({archetype}, {worstHostDemandPct:F0}% host load)"
                                                    : anyClockCappedVm
                                                        ? $"Degraded: CLOCK CAP ({c.WorstVmDelayMs:F0} ms delay — lower tier silicon)"
                                                        : archetype == MsrWorkloadArchetype.ThroughputBatch
                                                            ? $"Batch slowed to {liveBatchSpeedRatio:F2}x (CLOCK CAP / contention)"
                                                            : eval.PartialLanOversubscribed
                                                                ? "Degraded: LAN switch over-subscribed"
                                                                : c.WorstVmDelayMs > 0.5f
                                                                    ? $"Degraded: {c.WorstVmDelayMs:F0} ms {archetype} delay"
                                                                    : "Degraded: Rack thermally throttling";
                    c.HealthNote = reason + statusSuffix;
                }
                else if (eval.ProvisioningVms > 0)
                {
                    c.HealthNote = c.IsDedicatedGroup
                        ? $"Dedicated orchestrator cloning ({runningVms}/{totalOperational} online, {eval.ProvisioningVms} cloning)..."
                        : $"Deploying cluster ({runningVms}/{totalOperational} online, {eval.ProvisioningVms} cloning)...";
                }
                else if (!isSevere && !isMild)
                {
                    float previewHealth = Math.Min(100f, c.SlaHealth + dt * HealthyRecoveryPerSec * MsrDifficultyProfile.SlaRecoveryMult);
                    int healthInt = Mathf.RoundToInt(previewHealth);
                    int minPayInt = Mathf.RoundToInt(MsrHypervisorEngine.SlaPayoutMinHealth);
                    byte noteKind;
                    int ka = healthInt, kb = 0, kc = 0, kd = 0;

                    if (inNotice)
                    {
                        if (previewHealth < MsrHypervisorEngine.SlaPayoutMinHealth)
                        {
                            noteKind = 1;
                            kb = minPayInt;
                        }
                        else
                        {
                            noteKind = 2;
                            kb = ComputeFreqDisplayBucket(c.TotalLiveCpuMhz);
                        }
                    }
                    else if (c.Phase == MsrContractPhase.Migrating)
                    {
                        noteKind = 3;
                        ka = Mathf.RoundToInt(c.MigrationFraction * 100f);
                        kb = c.MigratingToGroup != null ? StringComparer.OrdinalIgnoreCase.GetHashCode(c.MigratingToGroup) : 0;
                    }
                    else if (c.Mode == MsrWorkloadMode.SlaContinuous && previewHealth < MsrHypervisorEngine.SlaPayoutMinHealth)
                    {
                        noteKind = 4;
                        kb = minPayInt;
                    }
                    else if (eval.StoppingVms > 0)
                    {
                        noteKind = 5;
                        kb = eval.StoppingVms;
                    }
                    else if (c.Mode == MsrWorkloadMode.BatchJob)
                    {
                        noteKind = c.BatchCheckpointBurstRemainingSec > 0.1f ? (byte)6 : (byte)7;
                        ka = Mathf.RoundToInt(c.BatchFraction * 100f);
                        kb = Mathf.RoundToInt(liveBatchSpeedRatio * 100f);
                    }
                    else if (c.IsDedicatedGroup)
                    {
                        noteKind = 8;
                        kb = ComputeFreqDisplayBucket(c.TotalLiveCpuMhz);
                        kc = c.ActiveVmCount;
                        kd = c.MaxVms;
                    }
                    else
                    {
                        noteKind = 9;
                        kb = ComputeFreqDisplayBucket(c.TotalLiveCpuMhz);
                    }

                    if (c._cachedHealthNoteKind != noteKind ||
                        c._cachedHealthNoteA != ka ||
                        c._cachedHealthNoteB != kb ||
                        c._cachedHealthNoteC != kc ||
                        c._cachedHealthNoteD != kd ||
                        string.IsNullOrEmpty(c.HealthNote) ||
                        !ReferenceEquals(c.HealthNote, c._cachedHealthNoteRef))
                    {
                        string built;
                        switch (noteKind)
                        {
                            case 1:
                                built = $"Notice period — recovering SLA ({previewHealth:F0}% < {MsrHypervisorEngine.SlaPayoutMinHealth:F0}% for 0 Cr exit)";
                                break;
                            case 2:
                                built = $"Notice period — healthy ({previewHealth:F0}% SLA · {MsrHardwareSpecs.FormatCpuFreqMhz(c.TotalLiveCpuMhz)} live)";
                                break;
                            case 3:
                                built = $"Live migrating -> '{c.MigratingToGroup}' ({c.MigrationFraction * 100f:F0}%)";
                                break;
                            case 4:
                                built = $"Recovering SLA ({previewHealth:F0}% — payout resumes at {MsrHypervisorEngine.SlaPayoutMinHealth:F0}%)";
                                break;
                            case 5:
                                built = $"Healthy ({previewHealth:F0}% SLA · {eval.StoppingVms} draining)";
                                break;
                            case 6:
                                built = $"Writing SAN checkpoint ({c.BatchFraction * 100f:F0}% · {liveBatchSpeedRatio:F2}x)";
                                break;
                            case 7:
                                built = $"Computing ({c.BatchFraction * 100f:F0}% · {liveBatchSpeedRatio:F2}x)";
                                break;
                            case 8:
                                built = $"Dedicated Lease Healthy ({previewHealth:F0}% SLA · {kc}/{kd} VMs · {MsrHardwareSpecs.FormatCpuFreqMhz(c.TotalLiveCpuMhz)} live)";
                                break;
                            default:
                                built = $"Healthy ({previewHealth:F0}% SLA · {MsrHardwareSpecs.FormatCpuFreqMhz(c.TotalLiveCpuMhz)} live)";
                                break;
                        }
                        c.HealthNote = built;
                        c._cachedHealthNoteRef = built;
                        c._cachedHealthNoteKind = noteKind;
                        c._cachedHealthNoteA = ka;
                        c._cachedHealthNoteB = kb;
                        c._cachedHealthNoteC = kc;
                        c._cachedHealthNoteD = kd;
                    }
                }

                if (c.Mode == MsrWorkloadMode.SlaContinuous)
                {
                    if (eval.OfflineVms == 0 && eval.MaintenanceParkedVms > 0)
                    {
                        // Graceful Maintenance park on 1-node standalone host: freeze SLA health cleanly
                    }
                    else if (isSevere)
                    {
                        float dropRate = GetSevereDropRatePerSec(c);
                        c.SlaHealth = Math.Max(0f, c.SlaHealth - dt * dropRate);
                        if (c.SlaHealth <= 0.01f)
                            MsrContractBillingService.FailContract(c, "SLA breached (0% health)", toRemove);
                    }
                    else if (isMild)
                    {
                        // Standard SLA mild trouble: bi-directionally converges toward 85% floor (never drains below 85%!)
                        if (c.SlaHealth > 85f)
                            c.SlaHealth = Math.Max(85f, c.SlaHealth - dt * MildDropPerSec * MsrDifficultyProfile.SlaDecayMult);
                        else if (c.SlaHealth < 85f)
                            c.SlaHealth = Math.Min(85f, c.SlaHealth + dt * 0.30f * MsrDifficultyProfile.SlaRecoveryMult);
                    }
                    else
                    {
                        c.SlaHealth = Math.Min(100f, c.SlaHealth + dt * HealthyRecoveryPerSec * MsrDifficultyProfile.SlaRecoveryMult);
                    }
                }

                // Publish live per-rack SLA health & fault flags for IC10 (Setting / Mode / Error pins!)
                if (c.Mode == MsrWorkloadMode.SlaContinuous)
                {
                    bool slaFault = c.SlaFaultSeverity != MsrSlaFaultSeverity.Nominal || c.SlaHealth < MsrHypervisorEngine.SlaPayoutMinHealth;
                    bool recordedAnyRack = false;
                    for (int vi = 0; vi < eval.OperationalVms.Count; vi++)
                    {
                        MsrRack12U hostRack = eval.OperationalVms[vi].Host?.Rack;
                        if (hostRack != null)
                        {
                            MsrHypervisorContext.RecordRackSlaTelemetry(hostRack.ReferenceId, c.SlaHealth, slaFault);
                            recordedAnyRack = true;
                        }
                    }
                    if (!recordedAnyRack || eval.OfflineVms > 0 || dedicatedFloorBreached)
                    {
                        if (net.ComputeByGroup.TryGetValue(c.GroupName, out var grpHosts))
                        {
                            for (int hi = 0; hi < grpHosts.Count; hi++)
                                if (grpHosts[hi].Rack != null)
                                    MsrHypervisorContext.RecordRackSlaTelemetry(grpHosts[hi].Rack.ReferenceId, c.SlaHealth, slaFault);
                        }
                        if (c.AnchorRackRefId != 0L)
                            MsrHypervisorContext.RecordRackSlaTelemetry(c.AnchorRackRefId, c.SlaHealth, slaFault);
                    }
                }

                if (toRemove.Contains(c)) continue;

                if (c.Mode == MsrWorkloadMode.SlaContinuous)
                {
                    if (c.IsDeployingInitialCluster)
                    {
                        c.LiveUsageIndex = MsrMeteredBilling.MinUsageIndex;
                        c.LiveRateCrHr = 0f;
                    }
                    else
                    {
                        float repYield = MsrGlobalMarketEngine.GetLiveReputationYieldMultiplier(c.Path);
                        MsrMeteredBillBreakdown bill = MsrMeteredBilling.EvaluateLiveBreakdown(
                            c, MsrDifficultyProfile.EffectivePayoutMult, c.LockedMarketRateMultiplier, repYield);
                        c.LiveUsageIndex = bill.UsageIndex;
                        c.LiveRateCrHr = bill.LiveRateCrHr;
                        MsrContractBillingService.ProcessSlaCycleTick(
                            c, dt, bill.UsageIndex, slaPayoutOk: !c.IsSlaPayoutSuspended, inNotice);
                    }

                    // Advance Fixed-Term timeline, Service Quality standing, final 1-2 Day Renewal/Churn, or mature cleanly at 0.0 s
                    // Pause term progression while VMs are parked in Maintenance Mode (prevents 0 W / 0 wear term completion)
                    if (!inNotice &&
                        eval.MaintenanceParkedVms == 0 &&
                        (c.Phase == MsrContractPhase.Running || c.Phase == MsrContractPhase.Migrating) &&
                        c.ContractTermSeconds > 1f)
                    {
                        c.TermElapsedSeconds += dt;
                        if (MsrWorkloadDirector.IsCleanDeliveryTick(
                            c.SlaFaultSeverity, c.SlaHealth, c.WorstVmDelayMs,
                            anyClockCappedVm, eval.AnyThrottling, worstVmIoWaitFrac))
                        {
                            c.TermCleanDeliverySec += dt;
                        }

                        if (!c.IsClearanceTrial)
                        {
                            float renWindowSec = MsrCalendarAndMarketMath.GetRenewalWindowSeconds(c.TermDays);
                            if (c.TermRemainingSeconds <= renWindowSec && c.RenewalState == MsrRenewalState.None)
                            {
                                float spotMarket = MsrGlobalMarketEngine.GetPathMarketMultiplier(c.Path);
                                MsrWorkloadDirector.EvaluateRenewalStanding(
                                    c.TermCleanRatio, spotMarket,
                                    out float proposedMarket, out bool clientDeclines, out _);
                                c.RenewalProposedTermDays = MsrCalendarAndMarketMath.ClampTermDays(c.TermDays);
                                c.RenewalProposedMarketMult = proposedMarket;
                                if (clientDeclines)
                                {
                                    c.RenewalState = MsrRenewalState.WillExpire;
                                    c.HealthNote = "Client declining renewal — chronic bottlenecks";
                                }
                                else
                                {
                                    c.RenewalState = MsrRenewalState.OfferPending;
                                }
                                MsrHypervisorContext.StateRevision++;
                            }
                        }

                        if (c.TermElapsedSeconds >= c.ContractTermSeconds)
                        {
                            MsrContractBillingService.CompleteMaturedTermOrRenew(c, toRemove);
                            if (toRemove.Contains(c))
                                continue;
                        }
                    }

                    // Dedicated Group tenants self-orchestrate VMs & SAN autonomously; shared contracts use manual Scale-Up Requests
                    if (!inNotice && !c.IsClearanceTrial)
                    {
                        if (c.IsDedicatedGroup)
                        {
                            if (!dedicatedFloorBreached)
                                TickDedicatedDynamicWorkload(net, c, dt, timeOfDay01);
                        }
                        else
                        {
                            TickHybridScaling(net, c, dt);
                        }
                    }
                }
                else
                {
                    // Checkpointed Batch Campaign + 3.0 s World-Load & 2.0 s Runtime Fault Debounce
                    c.BatchDeadlineRemainingSec -= dt;
                    if (c.BatchDeadlineRemainingSec <= 0f)
                    {
                        MsrContractBillingService.FailContract(c, "Batch deadline expired", toRemove);
                        continue;
                    }

                    // Pause Batch interruption debounce during Stage 2 ZFS Replica failover/cutover (~4s RTO / 12s Auto-FO)
                    // so Strict Batch jobs aren't killed at t=2s before failover completes and RPO rollback isn't overwritten!
                    bool inStage2ReplicaRecovery = c.AwaitingReplicaFailover || c.ReplicaFailoverCutoverRemainingSec > 0.01f;
                    bool hasBatchDrop = eval.OfflineVms > 0 || !eval.StorageOk || eval.NoLanSwitches || !eval.PinOk || !eval.BlackBoxOk;
                    if (MsrHypervisorContext.WorldLoadGraceRemainingSec <= 0f && !inStage2ReplicaRecovery)
                    {
                        if (hasBatchDrop)
                        {
                            c.BatchFaultDebounceSec += dt;
                            if (c.BatchFaultDebounceSec >= 2.0f)
                            {
                                if (c.BatchForbidInterruptions)
                                {
                                    MsrContractBillingService.FailContract(
                                        c, "Corrupted Run — strict Batch interrupted by host/SAN drop", toRemove);
                                    continue;
                                }

                                if (c.BatchProgressUnits > c.BatchLastCheckpointUnits + 0.01f && !c.BatchRolledBackThisOutage)
                                {
                                    c.BatchProgressUnits = c.BatchLastCheckpointUnits;
                                    c.BatchRolledBackThisOutage = true;
                                }
                                float ckptPct = c.BatchTotalUnits > 0.01f ? (c.BatchLastCheckpointUnits / c.BatchTotalUnits) * 100f : 0f;
                                c.HealthNote = $"Interrupted! Rolled back to {ckptPct:F0}% SAN checkpoint — restore host!";
                            }
                        }
                        else
                        {
                            c.BatchFaultDebounceSec = 0f;
                            c.BatchRolledBackThisOutage = false;
                        }
                    }
                    else
                    {
                        c.BatchFaultDebounceSec = 0f;
                    }

                    if (!hasBatchDrop)
                    {
                        float nextProgress = c.BatchProgressUnits + dt * liveBatchSpeedRatio;
                        if (c.BatchTotalUnits > 0.01f)
                        {
                            float curCkptFrac = c.BatchLastCheckpointUnits / c.BatchTotalUnits;
                            float nextCkptFrac = (float)(Math.Floor(curCkptFrac * 5f + 0.001f) + 1.0) * 0.20f;
                            if (nextCkptFrac <= 0.805f && (nextProgress / c.BatchTotalUnits) >= nextCkptFrac)
                            {
                                if (eval.SanFull)
                                {
                                    nextProgress = Math.Min(nextProgress, nextCkptFrac * c.BatchTotalUnits);
                                    c.HealthNote = $"SAN FULL — {nextCkptFrac * 100f:F0}% checkpoint write stalled!";
                                }
                                else
                                {
                                    c.BatchLastCheckpointUnits = nextCkptFrac * c.BatchTotalUnits;
                                    c.BatchCheckpointBurstRemainingSec = 6.0f;
                                }
                            }
                        }

                        c.BatchProgressUnits = nextProgress;
                        if (c.BatchProgressUnits >= c.BatchTotalUnits)
                        {
                            c.BatchProgressUnits = c.BatchTotalUnits;
                            if (c.UploadResultGb > 0.1f)
                            {
                                c.Phase = MsrContractPhase.Uploading;
                                c.TransferTotalGb = c.UploadResultGb;
                                c.TransferDoneGb = 0f;
                                c.HealthNote = "Compute done — uploading results over WAN...";
                            }
                            else
                            {
                                MsrContractBillingService.CompleteBatchContract(c, toRemove);
                            }
                        }
                    }
                }
            }

            MsrVmPlacementScheduler.TickClusterAutoDrs(net, contracts, dt);

            // Return pooled scratch objects cleanly so steady-state ticks allocate 0 B
            foreach (var kv in eligibleByGroup)
                ReturnScratchVmList(kv.Value);
            eligibleByGroup.Clear();

            for (int pi = 0; pi < prepStates.Count; pi++)
            {
                ContractPrepState prep = prepStates[pi];
                if (prep.EligibleVms != null)
                {
                    ReturnScratchVmList(prep.EligibleVms);
                    prep.EligibleVms = null;
                }
                if (prep.FinishedShutdowns != null)
                {
                    ReturnScratchVmList(prep.FinishedShutdowns);
                    prep.FinishedShutdowns = null;
                }
                if (prep.Eval != null)
                {
                    prep.Eval.Reset(_vmEvalPool);
                    _contractEvalPool.Push(prep.Eval);
                }
                prep.Reset();
                _prepPool.Push(prep);
            }
            prepStates.Clear();
            placedContracts.Clear();
            _placedHostByVm.Clear();
            _vmEstMhzByVm.Clear();
            _vmTierByVm.Clear();
            _offlinePinnedVmsScratch.Clear();
            _groupPackSubsetScratch.Clear();
        }

        private static bool CanHostFitOnAnyActivePeer(MsrNetworkBucket net, string clusterName, long excludeHostId, MsrVmInstance vm)
        {
            if (net == null || vm == null || !net.ComputeByGroup.TryGetValue(clusterName, out var hosts) || hosts == null)
                return false;
            for (int i = 0; i < hosts.Count; i++)
            {
                MsrComputeHostSlot s = hosts[i];
                if (s.IsDraining || s.Host == null || s.Host.HostRefId == excludeHostId) continue;
                if (s.FreeCpu >= vm.CpuCores && s.FreeRam >= vm.RamGb &&
                    s.FreeGpuCores >= vm.GpuCores && s.FreeGpuVram >= vm.GpuVramGb)
                    return true;
            }
            return false;
        }

        public static void TickHostMaintenanceDrains(List<MsrNetworkBucket> allBuckets, float dt)
        {
            if (MsrHypervisorContext.MaintenanceHosts.Count == 0) return;

            _maintKeysScratch.Clear();
            foreach (long hid in MsrHypervisorContext.MaintenanceHosts.Keys)
                _maintKeysScratch.Add(hid);

            bool anyCompleted = false;
            for (int ki = 0; ki < _maintKeysScratch.Count; ki++)
            {
                long hostRefId = _maintKeysScratch[ki];
                if (!MsrHypervisorContext.MaintenanceHosts.TryGetValue(hostRefId, out MsrHostMaintenanceRecord rec) ||
                    rec == null || rec.State != MsrHostMaintenanceState.Draining)
                    continue;

                // Storage Server Maintenance Drain: progress tracks live Storage vMotion evacuation off hostRefId
                if (MsrHypervisorContext.StorageArraysByRefId.ContainsKey(hostRefId) ||
                    MsrHypervisorContext.StorageServerByRefId.ContainsKey(hostRefId))
                {
                    MsrStorageMigrationService.GetServerOutgoingMoveProgress(hostRefId, out int movingCnt, out float moveProg01);
                    rec.DrainDurationSec = 1.0f;
                    rec.DrainElapsedSec = Mathf.Clamp01(moveProg01);
                    if (movingCnt == 0)
                    {
                        // Follow-up evacuation sweep: if any movable extents remain (e.g., previously in-flight DRS moves,
                        // redirected peer evacuations, or Stage 3 HA replica copies waiting to rebind off this shelf),
                        // drain/rebind them cleanly to 0.0 TB before completing PendingPoolMove or entering InMaintenance!
                        if (MsrStorageMigrationService.HasMovableHostedExtents(hostRefId))
                        {
                            MsrStorageMigrationService.TryStartMoveVolume(hostRefId, -1, 0L, -1, out _);
                            MsrStorageMigrationService.GetServerOutgoingMoveProgress(hostRefId, out int retryMoving, out float retryProg01);
                            if (retryMoving > 0)
                            {
                                rec.DrainElapsedSec = Mathf.Clamp01(retryProg01);
                                continue;
                            }
                            if (MsrStorageHaHealService.TryRebindDrainingHaReplicasOffShelf(hostRefId) > 0)
                            {
                                // Rebound replica copies onto surviving unfenced peers; let next tick's ReconcileAllVolumes
                                // clear LiveUsedTb/HostedVolumeCount so PendingPoolMove completes cleanly on the next tick.
                                rec.DrainElapsedSec = 0.95f;
                                continue;
                            }
                        }

                        if (MsrHypervisorContext.StorageArraysByRefId.TryGetValue(hostRefId, out MsrStorageArrayState drainArr) &&
                            drainArr != null && drainArr.HasPendingPoolMove)
                        {
                            string dstPoolKey = MsrStorageArrayMath.SanitizePoolName(drainArr.PendingPoolMoveTarget);
                            drainArr.HasPendingPoolMove = false;
                            drainArr.PendingPoolMoveTarget = string.Empty;

                            // Complete Drain & Move ONLY when evacuation truly cleared all hosted data off this VDEV!
                            if (!MsrStoragePoolService.DoesServerHoldHostedData(hostRefId, drainArr))
                            {
                                drainArr.PoolName = dstPoolKey;
                                MsrHypervisorContext.MaintenanceHosts.Remove(hostRefId);
                                MsrHypervisorContext.RdEvacuatedStorageRefIds.Remove(hostRefId);
                                MsrHypervisorContext.RequestImmediateNetworkSync();
                                anyCompleted = true;
                                continue;
                            }
                        }

                        rec.DrainElapsedSec = 1.0f;
                        rec.State = MsrHostMaintenanceState.InMaintenance;
                        anyCompleted = true;
                    }
                    continue;
                }

                rec.DrainElapsedSec += dt;
                if (rec.DrainElapsedSec < rec.DrainDurationSec)
                    continue;

                // Locate cluster peers for this host across active buckets
                MsrNetworkBucket hostBucket = null;
                string hostCluster = null;
                List<MsrComputeHostSlot> clusterHosts = null;
                if (allBuckets != null)
                {
                    for (int b = 0; b < allBuckets.Count && clusterHosts == null; b++)
                    {
                        foreach (var kv in allBuckets[b].ComputeByGroup)
                        {
                            for (int h = 0; h < kv.Value.Count; h++)
                            {
                                if (kv.Value[h].Host != null && kv.Value[h].Host.HostRefId == hostRefId)
                                {
                                    hostBucket = allBuckets[b];
                                    hostCluster = kv.Key;
                                    clusterHosts = kv.Value;
                                    break;
                                }
                            }
                            if (clusterHosts != null) break;
                        }
                    }
                }

                // Collect active non-draining peers and compute projected remaining room
                _maintPeerCapScratch.Clear();
                if (clusterHosts != null)
                {
                    for (int h = 0; h < clusterHosts.Count; h++)
                    {
                        MsrComputeHostSlot s = clusterHosts[h];
                        if (s.IsDraining || s.Host == null || s.Host.HostRefId == hostRefId) continue;
                        _maintPeerCapScratch[s.Host.HostRefId] = (s.MaxVcpu, s.Cap.RamGb, s.MaxVgpu, s.Cap.GpuVramGb);
                    }
                    // Subtract currently running VMs on peers
                    for (int ci = 0; ci < MsrHypervisorContext.ActiveContracts.Count; ci++)
                    {
                        MsrActiveContract c = MsrHypervisorContext.ActiveContracts[ci];
                        if (c.Phase == MsrContractPhase.Terminating && !c.IsInOffboardNotice) continue;
                        for (int vi = 0; vi < c.Vms.Count; vi++)
                        {
                            MsrVmInstance vm = c.Vms[vi];
                            if (vm.Status == MsrVmStatus.ShuttingDown || vm.HostComputeRefId == 0L) continue;
                            if (_maintPeerCapScratch.TryGetValue(vm.HostComputeRefId, out var cap))
                            {
                                _maintPeerCapScratch[vm.HostComputeRefId] = (
                                    cap.freeCpu - vm.CpuCores,
                                    cap.freeRam - vm.RamGb,
                                    cap.freeGpu - vm.GpuCores,
                                    cap.freeVram - vm.GpuVramGb);
                            }
                        }
                    }
                }

                // Collect hosted VMs on the draining host and evacuate or park cleanly
                _maintVmsScratch.Clear();
                for (int ci = 0; ci < MsrHypervisorContext.ActiveContracts.Count; ci++)
                {
                    MsrActiveContract c = MsrHypervisorContext.ActiveContracts[ci];
                    for (int vi = 0; vi < c.Vms.Count; vi++)
                    {
                        MsrVmInstance vm = c.Vms[vi];
                        if (vm.HostComputeRefId == hostRefId && vm.Status != MsrVmStatus.ShuttingDown)
                            _maintVmsScratch.Add(vm);
                    }
                }

                for (int vi = 0; vi < _maintVmsScratch.Count; vi++)
                {
                    MsrVmInstance vm = _maintVmsScratch[vi];
                    long bestPeerId = 0L;
                    int bestScore = int.MinValue;
                    if (clusterHosts != null)
                    {
                        for (int h = 0; h < clusterHosts.Count; h++)
                        {
                            MsrComputeHostSlot s = clusterHosts[h];
                            if (s.IsDraining || s.Host == null || s.Host.HostRefId == hostRefId) continue;
                            if (!_maintPeerCapScratch.TryGetValue(s.Host.HostRefId, out var cap)) continue;
                            if (cap.freeCpu < vm.CpuCores || cap.freeRam < vm.RamGb ||
                                cap.freeGpu < vm.GpuCores || cap.freeVram < vm.GpuVramGb)
                                continue;
                            int sc = cap.freeRam * 2 + cap.freeCpu + (vm.GpuCores == 0 && s.Cap.GpuCores > 0 ? -500 : 0);
                            if (sc > bestScore) { bestScore = sc; bestPeerId = s.Host.HostRefId; }
                        }
                    }

                    if (bestPeerId != 0L)
                    {
                        var cur = _maintPeerCapScratch[bestPeerId];
                        _maintPeerCapScratch[bestPeerId] = (
                            cur.freeCpu - vm.CpuCores,
                            cur.freeRam - vm.RamGb,
                            cur.freeGpu - vm.GpuCores,
                            cur.freeVram - vm.GpuVramGb);
                        vm.HostComputeRefId = bestPeerId;
                        if (vm.IsHostPinned) vm.IsHostPinned = false;
                        vm.IsMaintenanceParked = false;
                        if (vm.Status == MsrVmStatus.Offline) vm.Status = MsrVmStatus.Running;
                        vm.StatusNote = "Evacuated cleanly (Maintenance)";
                    }
                    else
                    {
                        vm.HostComputeRefId = 0L;
                        vm.HostComputeName = string.Empty;
                        vm.HostRackName = string.Empty;
                        vm.Status = MsrVmStatus.Offline;
                        vm.IsMaintenanceParked = true;
                        MsrLivingVmSim.ZeroVmLiveTelemetry(vm);
                        vm.StatusNote = "Parked (Host in Maintenance - zero crash penalty)";
                    }
                }

                rec.DrainElapsedSec = rec.DrainDurationSec;
                rec.State = MsrHostMaintenanceState.InMaintenance;
                anyCompleted = true;
            }

            if (anyCompleted)
            {
                MsrHypervisorContext.StateRevision++;
                MsrHypervisorContext.RequestImmediateNetworkSync();
            }
            _maintKeysScratch.Clear();
            _maintVmsScratch.Clear();
            _maintPeerCapScratch.Clear();
        }

        private static string CheckLiveDedicatedFloor(MsrNetworkBucket net, MsrActiveContract c)
        {
            if (net == null || c == null || !c.IsDedicatedGroup) return string.Empty;

            int onlineHosts = 0, onlineCpu = 0, onlineRam = 0, onlineGpuCores = 0, onlineGpuVram = 0;
            if (net.ComputeByGroup.TryGetValue(c.GroupName, out var hosts) && hosts != null)
            {
                onlineHosts = hosts.Count;
                for (int i = 0; i < hosts.Count; i++)
                {
                    onlineCpu += hosts[i].Cap.CpuCores;
                    onlineRam += hosts[i].Cap.RamGb;
                    onlineGpuCores += hosts[i].Cap.GpuCores;
                    onlineGpuVram += hosts[i].Cap.GpuVramGb;
                }
            }
            float onlineStorTb = net.StorageTbByGroup.TryGetValue(c.GroupName, out float stb) ? stb : 0f;
            float onlineStorIo = net.StorageIoByGroup.TryGetValue(c.GroupName, out float sio) ? sio : 0f;
            int ovcCap = MsrHypervisorContext.GetGroupOvercommitRatio(net.ScopeId, c.GroupName);

            if (c.MinGroupComputeHosts > 0 && onlineHosts < c.MinGroupComputeHosts)
                return $"{onlineHosts}/{c.MinGroupComputeHosts} Compute hosts online";
            if (c.MinGroupCpuCores > 0 && onlineCpu < c.MinGroupCpuCores)
                return $"{onlineCpu}/{c.MinGroupCpuCores} physical pCPU online";
            if (c.MinGroupRamGb > 0 && onlineRam < c.MinGroupRamGb)
                return $"{MsrHardwareSpecs.FormatCapacityGb(onlineRam)}/{MsrHardwareSpecs.FormatCapacityGb(c.MinGroupRamGb)} RAM online";
            if (c.MinGroupGpuCores > 0 && onlineGpuCores < c.MinGroupGpuCores)
                return $"{onlineGpuCores}/{c.MinGroupGpuCores} pGPU cores online";
            if (c.MinGroupGpuVramGb > 0 && onlineGpuVram < c.MinGroupGpuVramGb)
                return $"{onlineGpuVram}/{c.MinGroupGpuVramGb} GB VRAM online";
            if (c.MinGroupStorageTb > 0.01f && onlineStorTb < c.MinGroupStorageTb - 0.05f)
                return $"{MsrHardwareSpecs.FormatStorageTb(onlineStorTb)}/{MsrHardwareSpecs.FormatStorageTb(c.MinGroupStorageTb)} SAN online";
            if (c.MinGroupStorageIoGbps > 0.01f && onlineStorIo < c.MinGroupStorageIoGbps - 0.05f)
                return $"{onlineStorIo:F1}/{c.MinGroupStorageIoGbps:F0} GB/s SAN I/O online";
            if (c.MaxGroupOvercommitRatio > 0 && ovcCap > c.MaxGroupOvercommitRatio)
                return $"vCPU cap {ovcCap}:1 exceeds max {c.MaxGroupOvercommitRatio}:1";
            return string.Empty;
        }

        private static void TickDedicatedDynamicWorkload(MsrNetworkBucket net, MsrActiveContract c, float dt, float timeOfDay01)
        {
            if (net == null || c == null || !c.IsDedicatedGroup || c.Phase != MsrContractPhase.Running) return;

            c.DynamicOrchestratorTimerSec -= dt;
            if (c.DynamicOrchestratorTimerSec > 0f) return;

            c.DynamicOrchestratorTimerSec = 45f + MsrHypervisorContext.Rng.Next(45);

            // Diurnal orbital curve (DAY / NIGHT / 24-7) + gentle per-step randomness
            float jitter = (float)(MsrHypervisorContext.Rng.NextDouble() * 0.20 - 0.10);
            c.DynamicTargetLoadFrac = MsrLivingVmSim.EvaluateDedicatedTargetLoadFrac(
                c.DiurnalProfile, c.ContractId, timeOfDay01, jitter);

            int targetVms = Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(c.MinVms, c.MaxVms, c.DynamicTargetLoadFrac)), c.MinVms, c.MaxVms);
            int curActive = c.ActiveVmCount;

            net.ComputeByGroup.TryGetValue(c.GroupName, out var hosts);
            float capTb = net.StorageTbByGroup.TryGetValue(c.GroupName, out float ct) ? ct : 0f;
            float usedTb = net.StorageUsedTbByGroup.TryGetValue(c.GroupName, out float ut) ? ut : 0f;
            float sanThin = MsrHypervisorContext.GetGroupSanThinRatio(net.ScopeId, c.GroupName);
            float rdTb = MsrResearchEngine.GetGroupRdStorageUsedTb(net.ScopeId, c.GroupName);
            float liveTb = (net.StorageLiveTbByGroup.TryGetValue(c.GroupName, out float ltb) ? ltb : 0f) + rdTb;
            float freeVirtualTb = Math.Max(0f, capTb * sanThin - (usedTb + rdTb));
            float freeLiveSafeTb = Math.Max(0f, capTb * 0.92f - liveTb);
            float freeTb = Math.Min(freeVirtualTb, freeLiveSafeTb);

            // 1. Dynamic VM Scale-Up (1-2 VMs per wave, strictly checking single-host room!)
            if (curActive < targetVms && hosts != null && hosts.Count > 0)
            {
                int wantAdd = Math.Min(2, targetVms - curActive);
                float cloneSec = MsrHypervisorContext.ComputeContractCloneSeconds(c);
                for (int k = 0; k < wantAdd; k++)
                {
                    int slotIdx = Math.Max(0, c.NextVmSequence - 1);
                    MsrVmSpec nextSpec = MsrContractGenerator.ComputeVmSpecForActiveSlot(c, slotIdx);
                    if (freeTb < nextSpec.StorageTb + 0.5f) break;

                    // Verify at least one physical host currently has contiguous free room for nextSpec
                    MsrComputeHostSlot fitHost = null;
                    for (int h = 0; h < hosts.Count; h++)
                    {
                        MsrComputeHostSlot cand = hosts[h];
                        if (cand.FreeCpu >= nextSpec.CpuCores && cand.FreeRam >= nextSpec.RamGb &&
                            cand.FreeGpuCores >= nextSpec.GpuCores && cand.FreeGpuVram >= nextSpec.GpuVramGb)
                        {
                            fitHost = cand;
                            break;
                        }
                    }
                    if (fitHost == null) break;

                    MsrVmInstance spawned = MsrContractCommandService.CreateVmFromTemplate(c, MsrVmStatus.Provisioning, downloadGb: 0f);
                    spawned.LifecycleProgress = 0f;
                    spawned.LifecycleDurationSec = cloneSec;
                    spawned.StatusNote = "Autonomous clone from SAN";
                    c.Vms.Add(spawned);

                    // Reserve host capacity immediately for subsequent spawns in the same wave
                    fitHost.FreeCpu -= spawned.CpuCores;
                    fitHost.FreeRam -= spawned.RamGb;
                    fitHost.FreeGpuCores -= spawned.GpuCores;
                    fitHost.FreeGpuVram -= spawned.GpuVramGb;
                    freeTb = Math.Max(0f, freeTb - spawned.StorageTb);
                }
            }
            // 2. Dynamic VM Scale-Down (gracefully drain 1-2 scale-role worker VMs)
            else if (curActive > targetVms)
            {
                int wantDrop = Math.Min(2, curActive - targetVms);
                int activeLeft = curActive;
                int marked = 0;
                MsrContractGenerator.GetTopologyRoles(c.Path, c.Title, out _, out string[] scaleRoles);
                var scaleSet = _scaleRoleSetScratch;
                scaleSet.Clear();
                if (scaleRoles != null)
                    for (int r = 0; r < scaleRoles.Length; r++) scaleSet.Add(scaleRoles[r]);

                for (int pass = 0; pass < 3 && marked < wantDrop && activeLeft > c.MinVms; pass++)
                {
                    for (int i = c.Vms.Count - 1; i >= 0 && marked < wantDrop && activeLeft > c.MinVms; i--)
                    {
                        MsrVmInstance vm = c.Vms[i];
                        if (vm.Status == MsrVmStatus.ShuttingDown || vm.Status == MsrVmStatus.Provisioning) continue;
                        string role = MsrContractGenerator.ExtractRoleFromVmName(vm.Name);
                        MsrVmClass cls = MsrContractGenerator.GetEffectiveVmClass(vm);
                        if (pass == 0 && !scaleSet.Contains(role)) continue;
                        if (pass == 1 && cls == MsrVmClass.Control) continue;

                        vm.Status = MsrVmStatus.ShuttingDown;
                        vm.LifecycleProgress = 0f;
                        vm.LifecycleDurationSec = 4.0f + marked * 1.2f;
                        vm.StatusNote = "Autonomous scale-down 0%";
                        marked++;
                        activeLeft--;
                    }
                }
            }

            // 3. Dynamic SAN Dataset Allocation (smoothly grows/rotates SAN volumes inside contracted floor)
            float spanTb = Math.Max(0f, c.MaxExtraStorageTb - c.MinExtraStorageTb);
            if (spanTb >= 1f)
            {
                float prevExtra = c.CurrentExtraStorageTb;
                float targetExtra = Mathf.Lerp(c.MinExtraStorageTb, c.MaxExtraStorageTb, c.DynamicTargetLoadFrac);
                float maxStep = Math.Max(2f, spanTb * 0.28f);
                float nextExtra = Mathf.MoveTowards(c.CurrentExtraStorageTb, targetExtra, maxStep);
                // Respect both physical safety ceiling (no growth at >= 92% / SAN FULL) and Thin quota ceiling
                float virtHeadroomForExtra = Math.Max(0f, (capTb * sanThin - rdTb) - (usedTb - c.CurrentExtraStorageTb) - 1f);
                bool contractSanBlocked;
                if (c.VolumeExtents.Count > 0)
                {
                    MsrStorageVolumeReconciler.ComputeExtentListSanState(
                        c.VolumeExtents, net, c.GroupName,
                        out bool extLost, out bool extOff, out bool extSanFull, out _, out _, out _);
                    contractSanBlocked = extLost || extOff || extSanFull;
                }
                else
                {
                    contractSanBlocked = net.SanFullGroups.Contains(c.GroupName);
                }
                bool growthBlocked = contractSanBlocked || liveTb >= capTb * 0.92f;
                float maxAllowedExtra = growthBlocked
                    ? c.CurrentExtraStorageTb
                    : Math.Max(c.MinExtraStorageTb, virtHeadroomForExtra);
                nextExtra = Mathf.Clamp(nextExtra, c.MinExtraStorageTb, Math.Max(c.MinExtraStorageTb, Math.Min(c.MaxExtraStorageTb, maxAllowedExtra)));
                c.CurrentExtraStorageTb = Mathf.Round(nextExtra * 2f) * 0.5f;
                MsrLivingVmSim.OnExtraStorageChanged(c, prevExtra);
            }
        }

        private static void TickHybridScaling(MsrNetworkBucket net, MsrActiveContract c, float dt)
        {
            if (!c.CanScale || c.Phase != MsrContractPhase.Running) return;

            if (c.PendingOrder != null)
            {
                MsrChangeOrder ord = c.PendingOrder;

                // Optional per-Contract Auto-Approve toggle!
                if (c.AutoApproveScaling)
                {
                    if (ord.IsScaleDown)
                    {
                        MsrContractCommandService.ApplyScaleDown(c, ord);
                        return;
                    }
                    if (CanNetBucketFitOrder(net, c, ord))
                    {
                        MsrContractCommandService.ApplyScaleUp(c, ord);
                        return;
                    }
                }

                // Hybrid policy:
                // - Scale-Up orders have NO expiration timer (stay open as persistent client requests until Approved or Declined)
                // - Scale-Down notices count down their 10-minute notice window and auto-apply when elapsed
                if (ord.IsScaleDown)
                {
                    ord.ExpiresInSeconds -= dt;
                    if (ord.ExpiresInSeconds <= 0f)
                        MsrContractCommandService.ApplyScaleDown(c, ord);
                }
                return;
            }

            float cleanRatio = c.TermCleanRatio;
            // Exemplary ops (>=95% clean) earn 20% faster profitable Scale-Up upsells (0.80x cooldown); degraded (<75%) pause Scale-Up!
            float timerStepMult = cleanRatio >= 0.95f ? 1.25f : 1.0f;
            c.NextScalingTimerSec -= dt * timerStepMult;
            if (c.NextScalingTimerSec <= 0f)
            {
                c.NextScalingTimerSec = MsrContractCommandService.NextScalingCooldownSec();
                MsrChangeOrder ord = MsrContractGenerator.TryGenerateChangeOrder(c, MsrHypervisorContext.NextOrderId++, MsrHypervisorContext.Rng);
                if (ord != null && !ord.IsScaleDown && cleanRatio < 0.75f)
                    ord = null;
                if (ord != null)
                {
                    c.PendingOrder = ord;
                    if (c.AutoApproveScaling)
                    {
                        if (ord.IsScaleDown)
                            MsrContractCommandService.ApplyScaleDown(c, ord);
                        else if (CanNetBucketFitOrder(net, c, ord))
                            MsrContractCommandService.ApplyScaleUp(c, ord);
                    }
                }
            }
        }

        private static int[] _fitOrderRemCpuScratch = new int[32];
        private static int[] _fitOrderRemRamScratch = new int[32];
        private static int[] _fitOrderRemGpuScratch = new int[32];
        private static int[] _fitOrderRemVramScratch = new int[32];

        private static bool CanNetBucketFitOrder(MsrNetworkBucket net, MsrActiveContract c, MsrChangeOrder ord)
        {
            if (net.LanShortfall || net.TotalLanMaxServers <= 0 || net.TotalWanBandwidthGbps <= 0.01f)
                return false;

            int addVms = Math.Max(0, ord.DeltaVms);
            MsrVmAggregateSpec delta = MsrContractGenerator.ComputeScaleUpAggregate(c, addVms);
            float needTb = delta.StorageTb + Math.Max(0f, ord.DeltaExtraStorageTb);

            // Verify single-host contiguous bin-packing across non-draining hosts (never approve unplaceable fragmented VMs!)
            if (addVms > 0)
            {
                if (!net.ComputeByGroup.TryGetValue(c.GroupName, out var hosts) || hosts == null || hosts.Count == 0)
                    return false;

                int hostCount = hosts.Count;
                if (_fitOrderRemCpuScratch.Length < hostCount)
                {
                    int nextLen = Math.Max(hostCount, _fitOrderRemCpuScratch.Length * 2);
                    _fitOrderRemCpuScratch = new int[nextLen];
                    _fitOrderRemRamScratch = new int[nextLen];
                    _fitOrderRemGpuScratch = new int[nextLen];
                    _fitOrderRemVramScratch = new int[nextLen];
                }
                int[] remCpu = _fitOrderRemCpuScratch;
                int[] remRam = _fitOrderRemRamScratch;
                int[] remGpu = _fitOrderRemGpuScratch;
                int[] remVram = _fitOrderRemVramScratch;
                for (int i = 0; i < hostCount; i++)
                {
                    if (hosts[i].IsDraining)
                    {
                        remCpu[i] = 0;
                        remRam[i] = 0;
                        remGpu[i] = 0;
                        remVram[i] = 0;
                        continue;
                    }
                    remCpu[i] = Math.Max(0, hosts[i].FreeCpu);
                    remRam[i] = Math.Max(0, hosts[i].FreeRam);
                    remGpu[i] = Math.Max(0, hosts[i].FreeGpuCores);
                    remVram[i] = Math.Max(0, hosts[i].FreeGpuVram);
                }

                int curCount = c.Vms.Count;
                for (int k = 0; k < addVms; k++)
                {
                    MsrVmSpec sp = MsrContractGenerator.ComputeVmSpecForActiveSlot(c, curCount + k);
                    int bestHost = -1;
                    int bestSlack = int.MaxValue;
                    for (int h = 0; h < hosts.Count; h++)
                    {
                        if (remCpu[h] >= sp.CpuCores && remRam[h] >= sp.RamGb &&
                            remGpu[h] >= sp.GpuCores && remVram[h] >= sp.GpuVramGb)
                        {
                            int slack = remRam[h] - sp.RamGb;
                            if (slack < bestSlack) { bestSlack = slack; bestHost = h; }
                        }
                    }
                    if (bestHost < 0) return false;
                    remCpu[bestHost] -= sp.CpuCores;
                    remRam[bestHost] -= sp.RamGb;
                    remGpu[bestHost] -= sp.GpuCores;
                    remVram[bestHost] -= sp.GpuVramGb;
                }
            }

            if (c.VolumeExtents.Count > 0)
            {
                MsrStorageVolumeReconciler.ComputeExtentListSanState(
                    c.VolumeExtents, net, c.GroupName,
                    out bool extLost, out bool extOff, out bool extSanFull, out _, out _, out _);
                if (extLost || extOff || extSanFull)
                    return false;
            }
            else if (net.SanFullGroups.Contains(c.GroupName))
            {
                return false;
            }

            float totalTb = net.StorageTbByGroup.TryGetValue(c.GroupName, out float t) ? t : 0f;
            float totalIo = net.StorageIoByGroup.TryGetValue(c.GroupName, out float ioCap) ? ioCap : 0f;
            float activeIo = net.StorageActiveIoByGroup.TryGetValue(c.GroupName, out float ioAct) ? ioAct : 0f;
            float usedTb = net.StorageUsedTbByGroup.TryGetValue(c.GroupName, out float u) ? u : 0f;
            float liveCustTb = net.StorageLiveTbByGroup.TryGetValue(c.GroupName, out float lu) ? lu : 0f;
            float rdTb = MsrResearchEngine.GetGroupRdStorageUsedTb(net.ScopeId, c.GroupName);
            float sanThin = MsrHypervisorContext.GetGroupSanThinRatio(net.ScopeId, c.GroupName);
            if (delta.StorageIoGbps > 0.01f && activeIo + delta.StorageIoGbps > totalIo + 0.05f)
                return false;
            if (delta.WanGbps > 0.01f && net.ActiveWanTrafficGBps * 8f + delta.WanGbps > net.TotalWanBandwidthGbps + 0.05f)
                return false;
            return (totalTb * sanThin - (usedTb + rdTb)) >= needTb - 0.05f &&
                   (totalTb - (liveCustTb + rdTb)) > 0.05f;
        }

        private static void DegradeOrphanedContract(
            MsrActiveContract c, float dt, List<MsrActiveContract> toRemove)
        {
            if (c.Mode == MsrWorkloadMode.BatchJob)
            {
                c.BatchDeadlineRemainingSec -= dt;
                if (c.BatchDeadlineRemainingSec <= 0f)
                    MsrContractBillingService.FailContract(c, "Batch job deadline missed", toRemove);
                return;
            }

            float dropRate = GetSevereDropRatePerSec(c);
            c.SlaHealth = Math.Max(0f, c.SlaHealth - dt * dropRate);
            if (c.SlaHealth <= 0.01f)
                MsrContractBillingService.FailContract(c, "SLA breached (0% health)", toRemove);
        }
    }
}
