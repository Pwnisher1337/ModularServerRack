using System;
using System.Collections.Generic;
using System.Diagnostics;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
using Assets.Scripts.Networking;
using Assets.Scripts.Networks;
using ModularServerRack.UI;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Thin public orchestrator facade &amp; 0.5 s tick coordinator for the Modular Server Rack Hypervisor.
    /// Delegates state management, network topology, scheduling, workloads, billing, persistence, and telemetry
    /// to single-responsibility internal services under <c>Simulation/Hypervisor/</c>.
    /// </summary>
    public static class MsrHypervisorEngine
    {
        public const float SlaCycleSeconds = 60f;
        public const float SlaPayoutMinHealth = 80f;
        public const float DownloadFreeCancelGraceSec = 20f;
        public const float OfferRefreshIntervalSec = 300f;

        public const int DefaultOvercommitRatio = 2;
        public const MsrPlacementPolicy DefaultPlacementPolicy = MsrPlacementPolicy.Balanced;
        public const float DefaultSanThinRatio = 1.0f;

        public const byte LedFlagBusy = 1;
        public const byte LedFlagWarn = 2;
        public const byte LedFlagMaint = 4;

        // Live ephemeral R&D Worker VMs spawned across R&D Lab Cluster Compute Servers during active Research
        internal sealed class MsrRdVmEntry
        {
            public MsrVmInstance Vm;
            public long ScopeId;
            public string GroupName;
            public string ScopedGroupKey;
            public string ProjectTitle;
            public MsrResearchNodeId NodeId;
            public string SlotKey;
            public MsrResearchRoleKind RoleKind;
            public bool IsTransferWorker;
            public bool IsCoreFleet;
            public bool IsSweepWorker;
            public long HostRackRefId;
            public float EffectiveLoad;
            public float HostRpPerSec;
            public float EffectiveDelayMs;
            public bool IsClockBottlenecked;
            public bool DesiredThisTick;

            // Cached status-note inputs so identical rounded RP/s & delay strings are never re-allocated
            public byte CachedNoteKind;
            public int CachedNoteRpTenths;
            public int CachedNoteDelayInt;
            public int CachedNoteTier;
        }

        public static long AccountCredits => MsrHypervisorContext.AccountCredits;
        public static MsrPathReputation[] Reputations => MsrHypervisorContext.Reputations;
        public static List<MsrContractOffer> AvailableOffers => MsrHypervisorContext.AvailableOffers;
        public static List<MsrActiveContract> ActiveContracts => MsrHypervisorContext.ActiveContracts;
        public static List<MsrCompletedLogEntry> RecentHistory => MsrHypervisorContext.RecentHistory;
        public static int StateRevision => MsrHypervisorContext.StateRevision;
        public static bool OnboardingDismissed => MsrHypervisorContext.OnboardingDismissed;
        public static float MarketRateMultiplier => MsrHypervisorContext.MarketRateMultiplier;
        internal static bool HasImportedWorldSimThisLoad => MsrHypervisorContext.HasImportedWorldSimThisLoad;

        public static float GetNormalizedTimeOfDay01() => MsrHypervisorContext.GetNormalizedTimeOfDay01();

        public static MsrMeteredBillBreakdown EvaluateContractBill(MsrActiveContract c)
        {
            if (c == null)
                return MsrMeteredBilling.EvaluateLiveBreakdown(null, MsrDifficultyProfile.EffectivePayoutMult, 1.0f, 1.0f);
            return MsrMeteredBilling.EvaluateLiveBreakdown(
                c,
                MsrDifficultyProfile.EffectivePayoutMult,
                c.LockedMarketRateMultiplier,
                MsrGlobalMarketEngine.GetLiveReputationYieldMultiplier(c.Path));
        }

        internal static bool ResolveContractRenewal(int contractId, bool renew, out string feedback) =>
            MsrContractCommandService.ResolveContractRenewal(contractId, renew, out feedback);

        internal static void ComputeEarlyTerminationPenalty(MsrActiveContract c, out int buyoutCr, out int repLoss) =>
            MsrContractBillingService.ComputeEarlyTerminationPenalty(c, out buyoutCr, out repLoss);

        internal static int ComputeTermCompletionBonus(MsrActiveContract c) =>
            MsrContractBillingService.ComputeTermCompletionBonus(c);

        // =====================================================================
        // LIFECYCLE & 0.5-SECOND HYPERVISOR TICK PIPELINE
        // =====================================================================
        internal static void BeginWorldLoad() => MsrHypervisorContext.BeginWorldLoad();
        internal static void MarkWorldSimImported() => MsrHypervisorContext.MarkWorldSimImported();
        public static void RequestImmediateNetworkSync() => MsrHypervisorContext.RequestImmediateNetworkSync();
        public static void ResetAll() => MsrHypervisorContext.ResetAll();

        internal static void UpdateFrame(float unscaledDt)
        {
            bool running = GameManager.GameState == GameState.Running;
            if (!running)
            {
                if (MsrHypervisorContext.WasRunning)
                {
                    MsrHypervisorContext.WasRunning = false;
                    MsrHypervisorContext.HasImportedWorldSimThisLoad = false;
                    MsrHypervisorContext.ResetAll();
                    MsrPerfProfiler.ResetAll();
                }
                return;
            }

            if (!MsrHypervisorContext.WasRunning)
            {
                MsrHypervisorContext.WasRunning = true;
                MsrHypervisorContext.WorldLoadGraceRemainingSec = 3.0f;
                MsrHypervisorContext.TickAccumulator = MsrHypervisorContext.TickIntervalSeconds;
                MsrContractCommandService.EnsureOffersPopulated();
            }

            // Only advance simulation state on host/singleplayer (clients refresh read-only satellite view & read synced state)
            if (!GameManager.RunSimulation)
            {
                MsrSatelliteDishService.UpdateClientSatelliteView(unscaledDt);
                return;
            }

            float clampedDt = Mathf.Clamp(unscaledDt, 0f, 0.25f);
            MsrHypervisorContext.TickAccumulator += clampedDt;
            MsrHypervisorContext.NetworkSyncAccumulator += clampedDt;

            if (MsrHypervisorContext.TickAccumulator >= MsrHypervisorContext.TickIntervalSeconds)
            {
                float dt = Mathf.Min(MsrHypervisorContext.TickAccumulator, 2.0f);
                MsrHypervisorContext.TickAccumulator = 0f;
                StepSimulation(dt);
            }

            if (NetworkManager.IsServer && NetworkBase.Clients.Count > 0 &&
                (MsrHypervisorContext.NetworkSyncImmediateRequested ||
                 MsrHypervisorContext.NetworkSyncAccumulator >= MsrHypervisorContext.NetworkSyncIntervalSeconds))
            {
                MsrHypervisorContext.NetworkSyncImmediateRequested = false;
                MsrHypervisorContext.NetworkSyncAccumulator = 0f;
                long syncT0 = MsrPerfProfiler.Begin();
                MsrHypervisorPersistence.DispatchNetworkSimSync();
                MsrPerfProfiler.End(MsrPerfSection.SimNetSync, syncT0);
            }
        }

        private static readonly Dictionary<MsrNetworkBucket, List<MsrActiveContract>> _contractsByBucket =
            new Dictionary<MsrNetworkBucket, List<MsrActiveContract>>(8);
        private static readonly Stack<List<MsrActiveContract>> _contractListPool =
            new Stack<List<MsrActiveContract>>(8);
        private static readonly List<MsrActiveContract> _orphanedContracts = new List<MsrActiveContract>(8);
        private static readonly List<MsrActiveContract> _toRemoveContracts = new List<MsrActiveContract>(8);

        private static void StepSimulation(float dt)
        {
            bool profOn = MsrPerfProfiler.Enabled;
            long simT0 = profOn ? MsrPerfProfiler.Begin() : 0L;
            long memBefore = profOn ? GC.GetTotalMemory(false) : 0L;

            MsrTenderBoardService.TickTenderBoard(dt);

            MsrHypervisorContext.BeginSimTick(dt);

            // 1. Partition all active MsrRack12U instances into isolated Data Cable Network buckets
            long topoT0 = profOn ? MsrPerfProfiler.Begin() : 0L;
            var buckets = MsrHypervisorNetworkTopology.BuildNetworkBuckets();

            // 2. Match every Active Contract to its Data Cable Network bucket
            _contractsByBucket.Clear();
            _orphanedContracts.Clear();
            _toRemoveContracts.Clear();

            for (int i = 0; i < MsrHypervisorContext.ActiveContracts.Count; i++)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[i];
                MsrNetworkBucket match = MsrHypervisorNetworkTopology.FindBucketForContract(buckets, c);
                if (match != null)
                {
                    if (!_contractsByBucket.TryGetValue(match, out var list))
                    {
                        list = _contractListPool.Count > 0 ? _contractListPool.Pop() : new List<MsrActiveContract>(16);
                        _contractsByBucket[match] = list;
                    }
                    list.Add(c);
                }
                else
                {
                    _orphanedContracts.Add(c);
                }
            }
            if (profOn) MsrPerfProfiler.End(MsrPerfSection.SimTopology, topoT0);

            long sanTicks = 0L, xferTicks = 0L, vmSlaTicks = 0L, rdTicks = 0L;

            // 2b. Evaluate hardware RAID geometry -> reconcile LUNs & LiveUsedTb -> flush OpenZFS TXGs -> step Hot Spares/rebuilds
            long tSanArr = profOn ? Stopwatch.GetTimestamp() : 0L;
            MsrStorageArrayService.EvaluateArrayGeometryAndHealth(buckets, dt);
            MsrStorageVolumeReconciler.ReconcileAllVolumes(buckets, _contractsByBucket, dt);
            MsrStorageVolumeReconciler.StepAllVdevTxgFlushes(buckets, dt);
            MsrStorageArrayService.StepArraySparesAndRebuilds(buckets, dt);
            if (profOn) sanTicks += Stopwatch.GetTimestamp() - tSanArr;

            // 3. Pass A: SAN + WAN + same-site transfers across buckets, then cross-site drains & tunnel migrations
            for (int b = 0; b < buckets.Count; b++)
            {
                MsrNetworkBucket net = buckets[b];
                _contractsByBucket.TryGetValue(net, out var netContracts);

                long tSan = profOn ? Stopwatch.GetTimestamp() : 0L;
                MsrWorkloadSlaEvaluator.EvaluateBucketGroupSanState(net, netContracts);
                if (profOn) sanTicks += Stopwatch.GetTimestamp() - tSan;

                if (netContracts != null && netContracts.Count > 0)
                {
                    long tXf = profOn ? Stopwatch.GetTimestamp() : 0L;
                    MsrTransferPipeline.TickNetworkWanTransfers(net, netContracts, dt, _toRemoveContracts);
                    MsrTransferPipeline.TickNetworkLiveMigrations(net, netContracts, dt);
                    if (profOn) xferTicks += Stopwatch.GetTimestamp() - tXf;
                }
            }

            long tCross = profOn ? Stopwatch.GetTimestamp() : 0L;
            MsrWorkloadSlaEvaluator.TickHostMaintenanceDrains(buckets, dt);
            MsrTransferPipeline.TickCrossSiteLiveMigrations(buckets, _contractsByBucket, _contractListPool, dt);
            if (profOn) xferTicks += Stopwatch.GetTimestamp() - tCross;

            // Pass B: Placement, Auto-DRS & SLA / Batch evaluation per Production bucket
            for (int b = 0; b < buckets.Count; b++)
            {
                MsrNetworkBucket net = buckets[b];
                _contractsByBucket.TryGetValue(net, out var netContracts);

                if (netContracts != null && netContracts.Count > 0)
                {
                    long tVm = profOn ? Stopwatch.GetTimestamp() : 0L;
                    MsrWorkloadSlaEvaluator.TickNetworkVmPlacementAndSla(net, netContracts, dt, _toRemoveContracts);
                    if (profOn) vmSlaTicks += Stopwatch.GetTimestamp() - tVm;
                }
            }

            // Pass C: Living R&D Lab VM fleets across dedicated R&D Lab clusters (zero-rob strictly AFTER Production contracts!)
            long tRd = profOn ? Stopwatch.GetTimestamp() : 0L;
            MsrResearchWorkerScheduler.TickAllResearchLabs(buckets, dt);
            MsrResearchWorkerScheduler.FinalizeRdWorkerShutdownsAndIndices(buckets, dt);
            if (profOn) rdTicks += Stopwatch.GetTimestamp() - tRd;

            // Pass D: Storage vMotion, Storage DRS, Stage 2 ZFS Replication & Stage 3 Multi-Host HA Self-Healing
            // strictly AFTER foreground VM/WAN/R&D LiveIoGbps is accumulated
            // (eliminates 0.5 s feedback oscillation and guarantees background moves/replication use true spare zero-lag headroom!)
            long tSanMoves = profOn ? Stopwatch.GetTimestamp() : 0L;
            MsrStorageMigrationService.TickStorageVolumeMoves(buckets, _contractsByBucket, dt);
            MsrStorageDrsEngine.TickStorageDrs(buckets, _contractsByBucket, dt);
            MsrStorageReplicationService.TickReplicationStreamsAndAutoFailover(buckets, _contractsByBucket, dt);
            MsrStorageHaHealService.TickHaSelfHealingAndLanLatency(buckets, _contractsByBucket, dt);
            if (profOn) sanTicks += Stopwatch.GetTimestamp() - tSanMoves;

            // Enterprise SSD SMART TBW wear batch flush (every 5.0 s, zero-GC)
            MsrHypervisorContext.DiskWearAccumSec += dt;
            if (MsrHypervisorContext.DiskWearAccumSec >= MsrDiskWearService.FlushIntervalSeconds)
            {
                float wearWindowSec = MsrHypervisorContext.DiskWearAccumSec;
                MsrHypervisorContext.DiskWearAccumSec = 0f;
                MsrDiskWearService.FlushAccumulatedWear(buckets, wearWindowSec);
            }

            // Finalize 5-layer Enterprise Network Fabric live loads (Core Backplane, Access Uplinks, Firewall Inspection)
            // then push live lifecycle-scaled Compute, Storage, and Network loads to every Rack (real Watts & heat!)
            long pwrT0 = profOn ? MsrPerfProfiler.Begin() : 0L;
            for (int b = 0; b < buckets.Count; b++)
            {
                MsrNetworkBucket net = buckets[b];
                // ZFS Replication & HA RF=2/3 mirroring traverse Core Backplane across racks/switches
                net.Fabric.CrossSwitchLanGbps += (net.LiveSanReplicationLanGBps + net.LiveSyncHaReplicationLanGBps) * 8f;
                net.Fabric.FinalizeLiveTrafficPhysics(
                    net.ActiveWanTrafficGBps * 8f,
                    net.Fabric.NorthSouthSharedEncryptedGbps + net.Fabric.TransferSharedEncryptedGbps);
                MsrPowerTelemetryPublisher.ApplyRackLoads(net);
            }
            if (profOn) MsrPerfProfiler.End(MsrPerfSection.SimPower, pwrT0);

            // Step active orbital freight shuttles (stack-by-stack vending delivery & gas tanker pumping)
            MsrTradingEngine.TickDeliveries(dt);

            // Advance world-wide active Research project from all contributing Datacenter rooms
            long tRdAdv = profOn ? Stopwatch.GetTimestamp() : 0L;
            MsrResearchEngine.AdvanceActiveResearch(dt);
            if (profOn) rdTicks += Stopwatch.GetTimestamp() - tRdAdv;

            // 4. Orphaned contracts (all racks destroyed / unwired / removed) degrade SLA cleanly
            long tOrph = profOn ? Stopwatch.GetTimestamp() : 0L;
            MsrWorkloadSlaEvaluator.TickOrphanedContracts(_orphanedContracts, dt, _toRemoveContracts);
            if (profOn) vmSlaTicks += Stopwatch.GetTimestamp() - tOrph;

            for (int i = 0; i < _toRemoveContracts.Count; i++)
            {
                ReleaseDedicatedFirewallForContract(_toRemoveContracts[i]);
                MsrHypervisorContext.ActiveContracts.Remove(_toRemoveContracts[i]);
            }

            for (int b = 0; b < buckets.Count; b++)
            {
                if (_contractsByBucket.TryGetValue(buckets[b], out var list))
                {
                    list.Clear();
                    _contractListPool.Push(list);
                }
            }
            _contractsByBucket.Clear();
            _orphanedContracts.Clear();
            _toRemoveContracts.Clear();

            MsrHypervisorContext.StateRevision++;

            if (profOn)
            {
                double ticksToMs = 1000.0 / Stopwatch.Frequency;
                MsrPerfProfiler.RecordMs(MsrPerfSection.SimSanState, (float)(sanTicks * ticksToMs));
                MsrPerfProfiler.RecordMs(MsrPerfSection.SimTransfers, (float)(xferTicks * ticksToMs));
                MsrPerfProfiler.RecordMs(MsrPerfSection.SimVmSla, (float)(vmSlaTicks * ticksToMs));
                MsrPerfProfiler.RecordMs(MsrPerfSection.SimResearch, (float)(rdTicks * ticksToMs));

                int rackCnt = 0, compCnt = 0, storCnt = 0, grpCnt = 0, vmCnt = 0;
                for (int b = 0; b < buckets.Count; b++)
                {
                    MsrNetworkBucket bk = buckets[b];
                    rackCnt += bk.Racks.Count;
                    foreach (var kv in bk.ComputeByGroup) compCnt += kv.Value.Count;
                    foreach (var kv in bk.StorageByGroup) storCnt += kv.Value.Count;
                    grpCnt += bk.AllGroupNames.Count;
                }
                for (int i = 0; i < MsrHypervisorContext.ActiveContracts.Count; i++)
                    vmCnt += MsrHypervisorContext.ActiveContracts[i].Vms.Count;

                MsrPerfProfiler.CompleteSimTick(
                    dt, simT0, memBefore,
                    rackCnt, compCnt, storCnt, grpCnt,
                    MsrHypervisorContext.ActiveContracts.Count,
                    vmCnt,
                    MsrHypervisorContext.ActiveRdVms.Count);
            }
        }

        // =====================================================================
        // PUBLIC & INTERNAL QUERY / COMMAND FORWARDERS
        // =====================================================================
        public static void EnsureOffersPopulated() => MsrContractCommandService.EnsureOffersPopulated();
        public static void RefreshOffersNow() => MsrContractCommandService.RefreshOffersNow();
        public static void RefreshOffersWithSeed(int seed) => MsrContractCommandService.RefreshOffersWithSeed(seed);

        internal static long GetNetworkScopeId(CableNetwork dataNet, MsrRack12U fallbackRack = null) =>
            MsrHypervisorContext.GetNetworkScopeId(dataNet, fallbackRack);

        internal static long GetNetworkScopeId(MsrRack12U anchorRack) =>
            MsrHypervisorContext.GetNetworkScopeId(anchorRack);

        internal static long GetNetworkScopeId(MsrNetworkSnapshot snap) =>
            MsrHypervisorContext.GetNetworkScopeId(snap);

        internal static string MakeScopedGroupKey(long scopeId, string groupName) =>
            MsrHypervisorContext.MakeScopedGroupKey(scopeId, groupName);

        internal static bool TryParseScopedGroupKey(string rawKey, out long scopeId, out string cleanGroupName) =>
            MsrHypervisorContext.TryParseScopedGroupKey(rawKey, out scopeId, out cleanGroupName);

        internal static List<long> CollectActiveNetworkScopeIdsWithGroup(long excludeScopeId, string cleanGroupName) =>
            MsrHypervisorContext.CollectActiveNetworkScopeIdsWithGroup(excludeScopeId, cleanGroupName);

        internal static void OnRackDestroying(MsrRack12U dyingRack) =>
            MsrHypervisorContext.OnRackDestroying(dyingRack);

        public static void OnGroupRenamed(string oldName, string newName) =>
            MsrHypervisorContext.OnGroupRenamed(0L, null, oldName, newName);

        public static void OnGroupRenamed(long scopeId, HashSet<long> networkRackIds, string oldName, string newName) =>
            MsrHypervisorContext.OnGroupRenamed(scopeId, networkRackIds, oldName, newName);

        public static void OnGroupDeleted(string groupName) =>
            MsrHypervisorContext.OnGroupDeleted(0L, groupName);

        public static void OnGroupDeleted(long scopeId, string groupName) =>
            MsrHypervisorContext.OnGroupDeleted(scopeId, groupName);

        public static int NormalizeOvercommitRatio(int raw) =>
            MsrHypervisorContext.NormalizeOvercommitRatio(raw);

        public static int GetGroupOvercommitRatio(string groupName) =>
            MsrHypervisorContext.GetGroupOvercommitRatio(0L, groupName);

        public static int GetGroupOvercommitRatio(long scopeId, string groupName) =>
            MsrHypervisorContext.GetGroupOvercommitRatio(scopeId, groupName);

        public static void SetGroupOvercommitRatio(string groupName, int ratio) =>
            MsrHypervisorContext.SetGroupOvercommitRatio(0L, groupName, ratio);

        public static void SetGroupOvercommitRatio(long scopeId, string groupName, int ratio) =>
            MsrHypervisorContext.SetGroupOvercommitRatio(scopeId, groupName, ratio);

        public static MsrPlacementPolicy NormalizePlacementPolicy(int raw) =>
            MsrHypervisorContext.NormalizePlacementPolicy(raw);

        public static string FormatPlacementPolicyShort(MsrPlacementPolicy policy) =>
            MsrHypervisorContext.FormatPlacementPolicyShort(policy);

        public static MsrPlacementPolicy GetGroupPlacementPolicy(string groupName) =>
            MsrHypervisorContext.GetGroupPlacementPolicy(0L, groupName);

        public static MsrPlacementPolicy GetGroupPlacementPolicy(long scopeId, string groupName) =>
            MsrHypervisorContext.GetGroupPlacementPolicy(scopeId, groupName);

        public static void SetGroupPlacementPolicy(string groupName, MsrPlacementPolicy policy) =>
            MsrHypervisorContext.SetGroupPlacementPolicy(0L, groupName, policy);

        public static void SetGroupPlacementPolicy(long scopeId, string groupName, MsrPlacementPolicy policy) =>
            MsrHypervisorContext.SetGroupPlacementPolicy(scopeId, groupName, policy);

        public static float NormalizeSanThinRatio(float raw) =>
            MsrHypervisorContext.NormalizeSanThinRatio(raw);

        public static string FormatSanThinRatioShort(float ratio) =>
            MsrHypervisorContext.FormatSanThinRatioShort(ratio);

        public static float GetGroupSanThinRatio(string groupName) =>
            MsrHypervisorContext.GetGroupSanThinRatio(0L, groupName);

        public static float GetGroupSanThinRatio(long scopeId, string groupName) =>
            MsrHypervisorContext.GetGroupSanThinRatio(scopeId, groupName);

        public static void SetGroupSanThinRatio(string groupName, float ratio) =>
            MsrHypervisorContext.SetGroupSanThinRatio(0L, groupName, ratio);

        public static void SetGroupSanThinRatio(long scopeId, string groupName, float ratio) =>
            MsrHypervisorContext.SetGroupSanThinRatio(scopeId, groupName, ratio);

        public static MsrClusterHaPolicy GetClusterHaPolicy(long scopeId, string clusterName) =>
            MsrHypervisorContext.GetClusterHaPolicy(scopeId, clusterName);

        public static void SetClusterHaPolicy(long scopeId, string clusterName, MsrClusterHaPolicy policy) =>
            MsrHypervisorContext.SetClusterHaPolicy(scopeId, clusterName, policy);

        public static MsrClusterDrsMode GetClusterDrsMode(long scopeId, string clusterName) =>
            MsrHypervisorContext.GetClusterDrsMode(scopeId, clusterName);

        public static void SetClusterDrsMode(long scopeId, string clusterName, MsrClusterDrsMode mode) =>
            MsrHypervisorContext.SetClusterDrsMode(scopeId, clusterName, mode);

        public static MsrClusterRole GetClusterRole(long scopeId, string clusterName) =>
            MsrHypervisorContext.GetClusterRole(scopeId, clusterName);

        public static int GetClusterColorIndex(long scopeId, string clusterName) =>
            MsrHypervisorContext.GetClusterColorIndex(scopeId, clusterName);

        public static void SetClusterColorIndex(long scopeId, string clusterName, int colorIndex) =>
            MsrHypervisorContext.SetClusterColorIndex(scopeId, clusterName, colorIndex);

        public static bool IsClusterResearchLab(long scopeId, string clusterName) =>
            MsrHypervisorContext.GetClusterRole(scopeId, clusterName) == MsrClusterRole.ResearchLab;

        public static int CountContractsBlockingResearchRole(long scopeId, string clusterName) =>
            MsrHypervisorContext.CountContractsBlockingResearchRole(scopeId, clusterName);

        public static bool SetClusterRole(long scopeId, string clusterName, MsrClusterRole role, out string feedback) =>
            MsrHypervisorContext.SetClusterRole(scopeId, clusterName, role, out feedback);

        internal static MsrSiteNetworkConfig FindSiteNetworkConfig(long scopeId) =>
            MsrHypervisorContext.FindSiteNetworkConfig(scopeId);

        internal static MsrSiteNetworkConfig GetOrCreateSiteNetworkConfig(long scopeId) =>
            MsrHypervisorContext.GetOrCreateSiteNetworkConfig(scopeId);

        internal static MsrSiteNetworkConfig EnsureSiteIdentity(long scopeId) =>
            MsrHypervisorContext.EnsureSiteIdentity(scopeId);

        internal static bool RenameSiteNetwork(long scopeId, string newName) =>
            MsrHypervisorContext.RenameSiteNetwork(scopeId, newName);

        internal static bool HasCustomRackOrder(long scopeId) =>
            MsrHypervisorContext.HasCustomRackOrder(scopeId);

        internal static bool SetSiteRackOrder(long scopeId, IReadOnlyList<long> orderedRackIds) =>
            MsrHypervisorContext.SetSiteRackOrder(scopeId, orderedRackIds);

        internal static bool SetSatelliteDishIgnored(long scopeId, long dishRefId, bool ignored) =>
            MsrHypervisorContext.SetSatelliteDishIgnored(scopeId, dishRefId, ignored);

        internal static int CompareRacks(long scopeId, long refIdA, string nameA, long refIdB, string nameB) =>
            MsrHypervisorContext.CompareRacks(scopeId, refIdA, nameA, refIdB, nameB);

        internal static MsrVlanConfig GetSiteVlan(long scopeId, int vlanId) =>
            MsrHypervisorContext.GetSiteVlan(scopeId, vlanId);

        internal static MsrVeClusterConfig FindClusterConfig(long scopeId, string clusterName) =>
            MsrHypervisorContext.FindClusterConfig(scopeId, clusterName);

        internal static MsrVeClusterConfig GetOrCreateClusterConfig(long scopeId, string clusterName) =>
            MsrHypervisorContext.GetOrCreateClusterConfig(scopeId, clusterName);

        public static MsrHostMaintenanceState GetHostMaintenanceState(long hostRefId) =>
            MsrHypervisorContext.GetHostMaintenanceState(hostRefId);

        public static MsrHostMaintenanceRecord GetHostMaintenanceRecord(long hostRefId) =>
            MsrHypervisorContext.GetHostMaintenanceRecord(hostRefId);

        public static int GetHostedLiveCustVms(long computeUnitRefId) =>
            MsrHypervisorContext.GetHostedLiveCustVms(computeUnitRefId);

        public static MsrHostAffinityRole GetHostAffinityRole(long hostRefId) =>
            MsrHypervisorContext.GetHostAffinityRole(hostRefId);

        public static void SetHostAffinityRole(long hostRefId, MsrHostAffinityRole role) =>
            MsrHypervisorContext.SetHostAffinityRole(hostRefId, role);

        public static int RebalanceGroup(long scopeId, HashSet<long> networkRackIds, string groupName) =>
            MsrVmPlacementScheduler.RebalanceGroup(scopeId, networkRackIds, groupName);

        public static float GetRackWorstSlaHealth(long rackRefId) =>
            MsrHypervisorContext.GetRackWorstSlaHealth(rackRefId);

        public static bool HasRackSlaFault(long rackRefId) =>
            MsrHypervisorContext.HasRackSlaFault(rackRefId);

        public static float GetUnitLoad(long unitRefId) =>
            MsrHypervisorContext.GetUnitLoad(unitRefId);

        public static byte GetUnitLedFlags(long unitRefId) =>
            MsrHypervisorContext.GetUnitLedFlags(unitRefId);

        public static float GetHostLiveCpuMhz(long computeUnitRefId) =>
            MsrHypervisorContext.GetHostLiveCpuMhz(computeUnitRefId);

        public static int GetHostAllocatedVcpu(long computeUnitRefId) =>
            MsrHypervisorContext.GetHostAllocatedVcpu(computeUnitRefId);

        public static float GetHostLiveGpuMhz(long computeUnitRefId) =>
            MsrHypervisorContext.GetHostLiveGpuMhz(computeUnitRefId);

        public static int GetHostAllocatedVgpu(long computeUnitRefId) =>
            MsrHypervisorContext.GetHostAllocatedVgpu(computeUnitRefId);

        public static float GetHostCpuDelayMs(long computeUnitRefId) =>
            MsrHypervisorContext.GetHostCpuDelayMs(computeUnitRefId);

        public static float GetHostGpuDelayMs(long computeUnitRefId) =>
            MsrHypervisorContext.GetHostGpuDelayMs(computeUnitRefId);

        public static float GetGroupSanIoDelayMs(long scopeId, string groupName) =>
            MsrHypervisorContext.GetGroupSanIoDelayMs(scopeId, groupName);

        public static List<MsrVmInstance> GetHostedVms(long computeUnitRefId) =>
            MsrHypervisorContext.GetHostedVms(computeUnitRefId);

        internal static List<MsrRdVmEntry> GetRdVmsForSnapshot(MsrNetworkSnapshot snap) =>
            MsrHypervisorContext.GetRdVmsForSnapshot(snap);

        public static int GetReputationRank(MsrHostingPathKind path) =>
            MsrHypervisorContext.GetReputationRank(path);

        public static int GetHighestRank() =>
            MsrHypervisorContext.GetHighestRank();

        internal static List<MsrActiveContract> GetContractsForSnapshot(MsrNetworkSnapshot snap) =>
            MsrHypervisorContext.GetContractsForSnapshot(snap);

        internal static float ComputeOffboardNoticeSeconds(int tier) =>
            MsrHypervisorContext.ComputeOffboardNoticeSeconds(tier);

        internal static MsrGroupAllocation ComputeGroupAllocation(
            MsrNetworkSnapshot snap, string groupName, int excludeContractId = 0) =>
            MsrGroupAdmissionService.ComputeGroupAllocation(snap, groupName, excludeContractId);

        internal static float ComputeNetworkCommittedWanGbps(MsrNetworkSnapshot snap, int excludeContractId = 0) =>
            MsrGroupAdmissionService.ComputeNetworkCommittedWanGbps(snap, excludeContractId);

        internal static float ComputeNetworkExpectedWanGbps(MsrNetworkSnapshot snap, int excludeContractId = 0) =>
            MsrGroupAdmissionService.ComputeNetworkExpectedWanGbps(snap, excludeContractId);

        internal static MsrActiveContract FindDedicatedContractForGroup(
            MsrNetworkSnapshot snap, string groupName, int excludeContractId = 0) =>
            MsrGroupAdmissionService.FindDedicatedContractForGroup(snap, groupName, excludeContractId);

        internal static bool IsGroupBlackBoxDedicatedLocked(MsrNetworkSnapshot snap, string groupName) =>
            MsrGroupAdmissionService.IsGroupBlackBoxDedicatedLocked(snap, groupName);

        internal static bool CanGroupFit(
            MsrNetworkSnapshot snap,
            string groupName,
            int addCpu,
            int addRam,
            int addGpuCores,
            int addGpuVram,
            float addStorageTb,
            float addStorageIoGbps,
            float addWanGbps,
            int minWanTier,
            bool reqPinFirewall,
            bool reqBlackBoxL2,
            bool requireWanForDownload,
            int excludeContractId,
            out string reason,
            List<MsrVmSpec> incomingVmSpecs = null,
            int incomingTier = 1,
            MsrHostingPathKind incomingPath = MsrHostingPathKind.CloudVms,
            bool isDedicatedGroup = false,
            int minGrpHosts = 0,
            int minGrpCpu = 0,
            int minGrpRam = 0,
            int minGrpGpuCores = 0,
            int minGrpGpuVram = 0,
            float minGrpStorTb = 0f,
            float minGrpStorIo = 0f,
            int maxGrpOvc = 0,
            MsrDiurnalProfile incomingDiurnalProfile = MsrDiurnalProfile.AlwaysOn,
            int vlanId = 1,
            bool autoCreateIsolatedVlan = false,
            bool contractHasExternalWan = false) =>
            MsrGroupAdmissionService.CanGroupFit(
                snap, groupName, addCpu, addRam, addGpuCores, addGpuVram,
                addStorageTb, addStorageIoGbps, addWanGbps, minWanTier,
                reqPinFirewall, reqBlackBoxL2, requireWanForDownload, excludeContractId, out reason,
                incomingVmSpecs, incomingTier, incomingPath, isDedicatedGroup,
                minGrpHosts, minGrpCpu, minGrpRam, minGrpGpuCores, minGrpGpuVram,
                minGrpStorTb, minGrpStorIo, maxGrpOvc, incomingDiurnalProfile,
                vlanId, autoCreateIsolatedVlan, contractHasExternalWan);

        internal static bool CanAcceptOffer(MsrNetworkSnapshot snap, MsrContractOffer offer, string groupName, out string reason) =>
            MsrGroupAdmissionService.CanAcceptOffer(snap, offer, groupName, out reason);

        internal static bool CanAcceptOffer(
            MsrNetworkSnapshot snap, MsrContractOffer offer, string groupName, int vlanId, bool autoCreateIsolatedVlan, out string reason) =>
            MsrGroupAdmissionService.CanAcceptOffer(snap, offer, groupName, vlanId, autoCreateIsolatedVlan, out reason);

        internal static bool CanAcceptOfferStructural(
            MsrNetworkSnapshot snap, MsrContractOffer offer, string groupName, int vlanId, out string reason,
            long dedicatedFirewallRefId = 0L) =>
            MsrGroupAdmissionService.CanAcceptOfferStructural(snap, offer, groupName, vlanId, out reason, dedicatedFirewallRefId);

        internal static bool CanMigrateContractTo(MsrNetworkSnapshot snap, MsrActiveContract contract, string destGroup, out string reason) =>
            MsrGroupAdmissionService.CanMigrateContractTo(snap, contract, destGroup, out reason);

        internal static bool CanMigrateContractTo(
            MsrNetworkSnapshot srcSnap, MsrNetworkSnapshot dstSnap, MsrActiveContract contract,
            string destGroup, int destVlanId, bool autoCreateIsolatedVlan, out string reason,
            string destPoolName = null) =>
            MsrGroupAdmissionService.CanMigrateContractTo(srcSnap, dstSnap, contract, destGroup, destVlanId, autoCreateIsolatedVlan, out reason, destPoolName);

        internal static bool CanApproveChangeOrder(MsrNetworkSnapshot snap, MsrActiveContract contract, out string reason) =>
            MsrGroupAdmissionService.CanApproveChangeOrder(snap, contract, out reason);

        internal static bool AcceptOffer(MsrNetworkSnapshot snap, int offerId, string groupName, out string feedback) =>
            MsrContractCommandService.AcceptOffer(snap, offerId, groupName, out feedback);

        internal static bool AcceptOffer(
            MsrNetworkSnapshot snap, int offerId, string groupName, int vlanId, bool autoCreateIsolatedVlan,
            Dictionary<int, long> initialVmHosts, Dictionary<int, bool> initialVmPins, out string feedback,
            string preferredPoolName = null, long dedicatedFirewallRefId = 0L) =>
            MsrContractCommandService.AcceptOffer(snap, offerId, groupName, vlanId, autoCreateIsolatedVlan, initialVmHosts, initialVmPins, out feedback, preferredPoolName, dedicatedFirewallRefId);

        internal static bool StartContractMigration(MsrNetworkSnapshot snap, int contractId, string destGroup, out string feedback) =>
            MsrContractCommandService.StartContractMigration(snap, contractId, destGroup, out feedback);

        internal static bool StartContractMigration(
            MsrNetworkSnapshot srcSnap, MsrNetworkSnapshot dstSnap, int contractId,
            string destGroup, int destVlanId, bool autoCreateIsolatedVlan, out string feedback,
            string destPoolName = null) =>
            MsrContractCommandService.StartContractMigration(srcSnap, dstSnap, contractId, destGroup, destVlanId, autoCreateIsolatedVlan, out feedback, destPoolName);

        internal static bool CancelContractMigration(int contractId, out string feedback) =>
            MsrContractCommandService.CancelContractMigration(contractId, out feedback);

        internal static int ForceRecoverSplitQuorum(MsrNetworkSnapshot snap, string clusterName, out string feedback) =>
            MsrContractCommandService.ForceRecoverSplitQuorum(snap, clusterName, out feedback);

        internal static bool SetHostMaintenance(long hostRefId, bool enter, string clusterNameHint, out string feedback) =>
            MsrContractCommandService.SetHostMaintenance(hostRefId, enter, clusterNameHint, out feedback);

        public static bool TryGetLivePullHazard(long unitRefId, out int liveCustomerVms, out bool isDraining) =>
            MsrContractCommandService.TryGetLivePullHazard(unitRefId, out liveCustomerVms, out isDraining);

        public static void NotifyRecklessHostPull(long pulledHostRefId, string hostName) =>
            MsrContractCommandService.NotifyRecklessHostPull(pulledHostRefId, hostName);

        public static bool TryCheckSsdHotPullSanFull(MsrRack12U rack, string clusterName, int ssdTier, int replacementSsdTier = 0) =>
            MsrContractCommandService.TryCheckSsdHotPullSanFull(null, -1, rack, clusterName, ssdTier, replacementSsdTier);

        public static bool TryCheckSsdHotPullSanFull(MsrStorageServer srv, int bayIdx, MsrRack12U rack, string clusterName, int ssdTier, int replacementSsdTier = 0) =>
            MsrContractCommandService.TryCheckSsdHotPullSanFull(srv, bayIdx, rack, clusterName, ssdTier, replacementSsdTier);

        internal static int EvacuateGroup(MsrNetworkSnapshot snap, string srcGroup, string destGroup, out string feedback) =>
            MsrContractCommandService.EvacuateGroup(snap, srcGroup, destGroup, out feedback);

        internal static bool ResolveChangeOrder(MsrNetworkSnapshot snap, int contractId, int expectedOrderId, bool approve, out string feedback) =>
            MsrContractCommandService.ResolveChangeOrder(snap, contractId, expectedOrderId, approve, out feedback);

        internal static void SetAutoApprove(int contractId, bool enabled) =>
            MsrContractCommandService.SetAutoApprove(contractId, enabled);

        internal static bool SetVmHostPin(int contractId, int vmId, long targetHostRefId, bool pinned, out string feedback) =>
            MsrContractCommandService.SetVmHostPin(contractId, vmId, targetHostRefId, pinned, out feedback);

        internal static int UnpinHostVms(long hostRefId, out string feedback) =>
            MsrContractCommandService.UnpinHostVms(hostRefId, out feedback);

        internal static void SimulateMigrateHostVmsPreview(
            MsrNetworkSnapshot snap,
            long sourceHostRefId,
            long targetHostRefId,
            bool includePinned,
            out int movableCount,
            out int fittingCount,
            out int pinnedSkippedCount,
            out int blockedNoRoomCount) =>
            MsrContractCommandService.SimulateMigrateHostVmsPreview(
                snap, sourceHostRefId, targetHostRefId, includePinned,
                out movableCount, out fittingCount, out pinnedSkippedCount, out blockedNoRoomCount);

        internal static int MigrateHostVms(
            MsrNetworkSnapshot snap,
            long sourceHostRefId,
            long targetHostRefId,
            bool includePinned,
            bool pinOnTarget,
            out int skippedCount,
            out string feedback) =>
            MsrContractCommandService.MigrateHostVms(
                snap, sourceHostRefId, targetHostRefId, includePinned, pinOnTarget, out skippedCount, out feedback);

        internal static bool CancelContract(int contractId, out string feedback, bool forceImmediate = false) =>
            MsrContractCommandService.CancelContract(contractId, out feedback, forceImmediate);

        internal static bool SetStorageArrayMode(MsrStorageServer srv, MsrRaidMode newMode, out string feedback) =>
            MsrStorageCommandService.TrySetArrayMode(srv, newMode, out feedback);

        internal static bool SetStorageHotSpare(MsrStorageServer srv, int bayIdx, out string feedback) =>
            MsrStorageCommandService.TrySetHotSpare(srv, bayIdx, out feedback);

        internal static bool MoveStorageVolume(long srcStorageRefId, int contractId, long dstStorageRefId, int srcBayIdx, out string feedback) =>
            MsrStorageMigrationService.TryStartMoveVolume(srcStorageRefId, contractId, dstStorageRefId, srcBayIdx, out feedback);

        internal static bool ResyncFailedVolume(int contractId, out string feedback) =>
            MsrStorageCommandService.TryResyncFailedVolume(contractId, out feedback);

        internal static bool ExecuteBatchStorageAction(
            MsrBatchStorageOp op,
            int modeOrArg,
            IReadOnlyList<MsrStorageServer> targets,
            out int changedCount,
            out int skippedCount,
            out string feedback) =>
            MsrStorageCommandService.ExecuteBatchStorageAction(op, modeOrArg, targets, out changedCount, out skippedCount, out feedback);

        public static MsrPlacementPolicy GetStoragePoolPolicy(long scopeId, string groupName, string poolName) =>
            MsrHypervisorContext.GetStoragePoolPolicy(scopeId, groupName, poolName);

        public static MsrRaidMode GetStoragePoolVdevMode(long scopeId, string groupName, string poolName) =>
            MsrHypervisorContext.GetStoragePoolVdevMode(scopeId, groupName, poolName);

        public static MsrStoragePoolRedundancyMode GetStoragePoolRedundancyMode(long scopeId, string groupName, string poolName) =>
            MsrHypervisorContext.GetStoragePoolRedundancyMode(scopeId, groupName, poolName);

        public static void GetStoragePoolReplicationConfig(
            long scopeId, string groupName, string poolName,
            out string replicaTargetStored, out int snapshotRpoSeconds, out bool autoFailover) =>
            MsrHypervisorContext.GetStoragePoolReplicationConfig(scopeId, groupName, poolName, out replicaTargetStored, out snapshotRpoSeconds, out autoFailover);

        public static bool IsPoolReplicaTarget(long scopeId, string groupName, string poolName) =>
            MsrHypervisorContext.IsPoolReplicaTarget(scopeId, groupName, poolName);

        public static MsrZpoolReplicationState FindReplicationState(long scopeId, string groupName, string primaryPoolName) =>
            MsrHypervisorContext.FindReplicationState(scopeId, groupName, primaryPoolName);

        public static string GetGroupRdStoragePool(long scopeId, string groupName) =>
            MsrHypervisorContext.GetGroupRdStoragePool(scopeId, groupName);

        internal static bool ExecuteStoragePoolAction(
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
            bool autoFailoverEnabled = false) =>
            MsrStoragePoolService.ExecuteStoragePoolAction(
                scopeId, groupName, op, poolName, policy, targetServers, contractId, out feedback,
                vdevMode, destPoolName, redundancyMode, snapshotRpoSeconds, autoFailoverEnabled);

        internal static bool HasStorageAllocatedVolumes(long storageRefId) =>
            MsrHypervisorContext.HasStorageAllocatedVolumes(storageRefId);

        internal static MsrStorageArrayState GetStorageArrayState(long storageRefId) =>
            MsrHypervisorContext.GetStorageArrayState(storageRefId);

        internal static bool ExecuteCardPayout(
            int txId, long requestedAmount, long[] cardRefIds, out long totalPaid, out int cardsCredited, out string feedback) =>
            MsrContractCommandService.ExecuteCardPayout(txId, requestedAmount, cardRefIds, out totalPaid, out cardsCredited, out feedback);

        internal static bool ExecuteCardDeposit(
            int txId, long requestedAmount, long[] cardRefIds, out long totalDeposited, out int cardsDebited, out string feedback) =>
            MsrContractCommandService.ExecuteCardDeposit(txId, requestedAmount, cardRefIds, out totalDeposited, out cardsDebited, out feedback);

        internal static bool ExecuteCardDebtPayment(
            int txId, long[] cardRefIds, out long totalPaid, out int cardsDebited, out string feedback) =>
            MsrContractCommandService.ExecuteCardDebtPayment(txId, cardRefIds, out totalPaid, out cardsDebited, out feedback);

        internal static void ComputeContractBreachPenalty(
            MsrWorkloadMode mode,
            int payoutPerCycle,
            int reputationReward,
            bool strictZeroThrottle,
            bool requiresBlackBoxL2,
            out int creditFine,
            out int repLoss) =>
            MsrContractBillingService.ComputeContractBreachPenalty(
                mode, payoutPerCycle, reputationReward, strictZeroThrottle, requiresBlackBoxL2, out creditFine, out repLoss);

        internal static void ComputeOfferBreachPenalty(MsrContractOffer offer, out int creditFine, out int repLoss) =>
            MsrContractBillingService.ComputeOfferBreachPenalty(offer, out creditFine, out repLoss);

        internal static void ComputeActiveBreachPenalty(MsrActiveContract c, out int creditFine, out int repLoss) =>
            MsrContractBillingService.ComputeActiveBreachPenalty(c, out creditFine, out repLoss);

        internal static float ComputeUnhealthyOffboardScale(float slaHealth) =>
            MsrContractBillingService.ComputeUnhealthyOffboardScale(slaHealth);

        internal static void ComputeUnhealthyOffboardPenalty(MsrActiveContract c, out int creditFine, out int repLoss) =>
            MsrContractBillingService.ComputeUnhealthyOffboardPenalty(c, out creditFine, out repLoss);

        internal static void ReleaseDedicatedFirewallForContract(MsrActiveContract c)
        {
            if (c == null) return;
            long fwId = c.DedicatedFirewallRefId;
            if (fwId != 0L && MsrFirewallEndpoints.FindActive(fwId) is MsrFirewallAppliance app &&
                app.BoundContractId == c.ContractId)
            {
                app.SetDedicatedMode(isDedicated: true, boundContractId: 0);
            }
            c.DedicatedFirewallRefId = 0L;
        }

        internal static bool TryGetLiveSiteFabric(long scopeId, out MsrSiteEnterpriseFabric fabric)
        {
            return MsrHypervisorNetworkTopology.TryGetFabricForScope(scopeId, out fabric);
        }

        public static bool SetServerAccessSwitchPin(long scopeId, long serverRefId, long accessSwitchRefId)
        {
            if (scopeId <= 0L || serverRefId == 0L) return false;
            MsrSiteNetworkConfig cfg = MsrHypervisorContext.GetOrCreateSiteNetworkConfig(scopeId);
            if (cfg == null) return false;
            if (!cfg.SetServerAccessPin(serverRefId, accessSwitchRefId)) return false;
            MsrHypervisorContext.StateRevision++;
            MsrHypervisorContext.RequestImmediateNetworkSync();
            return true;
        }

        public static bool SetServerDualHomedHa(long scopeId, long serverRefId, bool dualHomed)
        {
            if (scopeId <= 0L || serverRefId == 0L) return false;
            MsrSiteNetworkConfig cfg = MsrHypervisorContext.GetOrCreateSiteNetworkConfig(scopeId);
            if (cfg == null) return false;
            if (!cfg.SetServerDualHomed(serverRefId, dualHomed)) return false;
            MsrHypervisorContext.StateRevision++;
            MsrHypervisorContext.RequestImmediateNetworkSync();
            return true;
        }

        internal static MsrRack12U FindPrimaryPersistenceRack() =>
            MsrHypervisorPersistence.FindPrimaryPersistenceRack();

        public static bool IsPrimaryPersistenceRack(MsrRack12U rack) =>
            MsrHypervisorPersistence.IsPrimaryPersistenceRack(rack);

        internal static bool IsPrimaryFallbackSyncMotherboard(MsrRackControlMotherboard mobo) =>
            MsrHypervisorPersistence.IsPrimaryFallbackSyncMotherboard(mobo);

        public static string ExportSerializedState() =>
            MsrHypervisorPersistence.ExportSerializedState();

        public static string ExportNetworkSyncState() =>
            MsrHypervisorPersistence.ExportNetworkSyncState();

        public static void ImportSerializedState(string payload) =>
            MsrHypervisorPersistence.ImportSerializedState(payload);

        public static void ImportNetworkSyncState(string payload) =>
            MsrHypervisorPersistence.ImportNetworkSyncState(payload);

        internal static string Esc(string s) => MsrHypervisorPersistence.Esc(s);
        internal static string Unesc(string s) => MsrHypervisorPersistence.Unesc(s);
    }
}
