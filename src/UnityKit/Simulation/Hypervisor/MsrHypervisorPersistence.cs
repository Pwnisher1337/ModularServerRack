using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Assets.Scripts;
using ModularServerRack.UI;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Culture-invariant serialization to <c>world.xml</c> and live multiplayer network sync payloads.
    /// </summary>
    internal static class MsrHypervisorPersistence
    {
        public static MsrRack12U FindPrimaryPersistenceRack()
        {
            MsrRack12U best = null;
            foreach (MsrRack12U rack in MsrRack12U.ActiveRacks)
            {
                if (rack == null || rack.IsBeingDestroyed || rack.IsCursor || rack.ReferenceId <= 0L) continue;
                if (best == null || rack.ReferenceId < best.ReferenceId)
                    best = rack;
            }
            return best;
        }

        public static bool IsPrimaryPersistenceRack(MsrRack12U rack)
        {
            return rack != null && FindPrimaryPersistenceRack() == rack;
        }

        private static MsrRackControlMotherboard FindPrimaryFallbackMotherboard()
        {
            if (FindPrimaryPersistenceRack() != null) return null;
            MsrRackControlMotherboard best = null;
            foreach (MsrRackControlMotherboard mobo in MsrRackControlMotherboard.ActiveMotherboards)
            {
                if (mobo == null || mobo.IsBeingDestroyed || mobo.IsCursor || mobo.ReferenceId <= 0L) continue;
                if (best == null || mobo.ReferenceId < best.ReferenceId)
                    best = mobo;
            }
            return best;
        }

        public static bool IsPrimaryFallbackSyncMotherboard(MsrRackControlMotherboard mobo)
        {
            return mobo != null && FindPrimaryFallbackMotherboard() == mobo;
        }

        public static void DispatchNetworkSimSync()
        {
            MsrRack12U primaryRack = FindPrimaryPersistenceRack();
            if (primaryRack != null)
            {
                primaryRack.QueueNetworkSimSync();
                return;
            }
            FindPrimaryFallbackMotherboard()?.QueueNetworkSimSync();
        }

        public static string ExportSerializedState()
        {
            var sb = new StringBuilder(2560);
            AppendCoreSerializedLines(sb);
            MsrGlobalMarketEngine.AppendHistorySerializedLines(sb);
            return sb.ToString();
        }

        public static string ExportNetworkSyncState()
        {
            var inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder(4096);
            AppendCoreSerializedLines(sb);

            for (int i = 0; i < MsrHypervisorContext.ActiveContracts.Count; i++)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[i];
                MsrTelemetryWireCodec.AppendContractTelemetryLine(sb, c);

                for (int v = 0; v < c.Vms.Count; v++)
                    MsrTelemetryWireCodec.AppendVmTelemetryLine(sb, c.ContractId, v, c.Vms[v]);
            }

            var utelIds = new HashSet<long>(MsrHypervisorContext.UnitLoadByRefId.Keys);
            foreach (long k in MsrHypervisorContext.UnitLedFlagsByRefId.Keys) utelIds.Add(k);
            foreach (long k in MsrHypervisorContext.HostLiveCpuMhzByRefId.Keys) utelIds.Add(k);
            foreach (long k in MsrHypervisorContext.HostAllocatedVcpuByRefId.Keys) utelIds.Add(k);
            foreach (long k in MsrHypervisorContext.HostCpuDelayMsByRefId.Keys) utelIds.Add(k);
            foreach (long k in MsrHypervisorContext.HostGpuDelayMsByRefId.Keys) utelIds.Add(k);
            foreach (long k in MsrHypervisorContext.HostLiveGpuMhzByRefId.Keys) utelIds.Add(k);
            foreach (long k in MsrHypervisorContext.HostAllocatedVgpuByRefId.Keys) utelIds.Add(k);
            foreach (long k in MsrHypervisorContext.HostedLiveCustVmsByRefId.Keys) utelIds.Add(k);
            foreach (long k in MsrHypervisorContext.MaintenanceHosts.Keys) utelIds.Add(k);
            foreach (long uid in utelIds)
            {
                float uLoad = MsrHypervisorContext.UnitLoadByRefId.TryGetValue(uid, out float l) ? l : 0f;
                byte uFlags = MsrHypervisorContext.UnitLedFlagsByRefId.TryGetValue(uid, out byte fl) ? fl : (byte)0;
                float uMhz = MsrHypervisorContext.HostLiveCpuMhzByRefId.TryGetValue(uid, out float m) ? m : 0f;
                int uVcpu = MsrHypervisorContext.HostAllocatedVcpuByRefId.TryGetValue(uid, out int vc) ? vc : 0;
                float uCpuDelay = MsrHypervisorContext.HostCpuDelayMsByRefId.TryGetValue(uid, out float cd) ? cd : 0f;
                float uGpuDelay = MsrHypervisorContext.HostGpuDelayMsByRefId.TryGetValue(uid, out float gd) ? gd : 0f;
                float uGpuMhz = MsrHypervisorContext.HostLiveGpuMhzByRefId.TryGetValue(uid, out float gm) ? gm : 0f;
                int uVgpu = MsrHypervisorContext.HostAllocatedVgpuByRefId.TryGetValue(uid, out int vg) ? vg : 0;
                int uCustVms = MsrHypervisorContext.HostedLiveCustVmsByRefId.TryGetValue(uid, out int cv) ? cv : 0;
                MsrHostMaintenanceState uMaint = MsrHypervisorContext.GetHostMaintenanceState(uid);
                sb.AppendLine(string.Format(inv, "UTEL|{0}|{1:R}|{2}|{3:R}|{4}|{5:R}|{6:R}|{7:R}|{8}|{9}|{10}",
                    uid, uLoad, (int)uFlags, uMhz, uVcpu, uCpuDelay, uGpuDelay, uGpuMhz, uVgpu, uCustVms, (int)uMaint));
            }

            foreach (var kv in MsrHypervisorContext.GroupSanIoDelayMsByKey)
                sb.AppendLine(string.Format(inv, "GSAN|{0}|{1:R}", Esc(kv.Key), kv.Value));

            foreach (var kv in MsrHypervisorContext.StorageArraysByRefId)
            {
                MsrStorageArrayState arr = kv.Value;
                if (arr == null || arr.StorageRefId == 0L) continue;
                MsrTelemetryWireCodec.AppendArrayTelemetryLine(sb, arr);
            }

            for (int i = 0; i < MsrHypervisorContext.ActiveRdVms.Count; i++)
            {
                MsrHypervisorEngine.MsrRdVmEntry e = MsrHypervisorContext.ActiveRdVms[i];
                MsrVmInstance vm = e.Vm;
                sb.AppendLine(string.Format(inv,
                    "RDVM|{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}|{8}|{9}|{10}|{11}|{12}|{13}|{14}|{15}|{16:R}|{17:R}|{18:R}|{19:R}|{20:R}|{21}|{22:R}|{23:R}|{24:R}|{25:R}|{26:R}|{27}|{28}|{29}|{30}|{31:R}|{32}|{33}|{34:R}",
                    vm.VmId, Esc(vm.Name), vm.CpuCores, vm.RamGb, vm.GpuCores, vm.GpuVramGb,
                    (int)vm.Status, vm.HostComputeRefId, Esc(vm.HostComputeName), Esc(vm.HostRackName),
                    e.HostRackRefId, e.ScopeId, Esc(e.GroupName), Esc(e.ProjectTitle), (int)e.NodeId,
                    e.IsTransferWorker ? 1 : 0, vm.LifecycleProgress, vm.LifecycleDurationSec,
                    vm.DemandCpuMhz, vm.LiveCpuMhz, vm.LiveCpuDuty, Esc(vm.StatusNote),
                    vm.LiveRamGb, vm.LiveGpuMhz,
                    vm.LiveStorageIoGbps, vm.LiveWanGbps, vm.LiveLanGbps,
                    Esc(e.SlotKey), (int)e.RoleKind, e.IsCoreFleet ? 1 : 0, e.IsSweepWorker ? 1 : 0,
                    vm.EffectiveDelayMs, vm.IsCpuClockCapped ? 1 : 0, vm.IsGpuClockCapped ? 1 : 0, vm.DemandGpuMhz));
            }

            var liveBuckets = MsrHypervisorNetworkTopology.LastBuckets;
            if (liveBuckets != null)
            {
                for (int bi = 0; bi < liveBuckets.Count; bi++)
                {
                    MsrNetworkBucket b = liveBuckets[bi];
                    if (b == null || b.ScopeId <= 0L) continue;
                    MsrSiteEnterpriseFabric fab = b.Fabric;
                    MsrTieredWanResult tw = fab.TieredWan;
                    sb.AppendLine(string.Format(inv,
                        "FTEL|{0}|{1:R}|{2:R}|{3:R}|{4:R}|{5:R}|{6:R}|{7:R}|{8:R}|{9:R}|{10:R}|{11:R}|{12:R}|{13:R}|{14:R}|{15:R}|{16:R}|{17:R}|{18:R}",
                        b.ScopeId,
                        fab.CrossSwitchLanGbps,
                        fab.NorthSouthSharedWanGbps,
                        fab.NorthSouthSharedEncryptedGbps,
                        fab.TransferSharedWanGbps,
                        fab.TransferSharedEncryptedGbps,
                        b.ActiveWanTrafficGBps * 8f,
                        tw.CardGbpsT1, tw.CardGbpsT2, tw.CardGbpsT3, tw.CardGbpsT4,
                        tw.DishGbpsT1, tw.DishGbpsT2, tw.DishGbpsT3, tw.DishGbpsT4,
                        tw.EffectiveAtLeastT1, tw.EffectiveAtLeastT2, tw.EffectiveAtLeastT3, tw.EffectiveAtLeastT4));

                    for (int si = 0; si < fab.AccessSwitchCount; si++)
                    {
                        MsrAccessSwitchNode sw = fab.AccessSwitches[si];
                        if (sw.UnitRefId != 0L && sw.LiveUplinkTrafficGbps > 0.001f)
                            sb.AppendLine(string.Format(inv, "FUTL|{0}|{1}|{2:R}", b.ScopeId, sw.UnitRefId, sw.LiveUplinkTrafficGbps));
                    }

                    foreach (var dkv in fab.DedicatedFwLiveWanGbps)
                    {
                        if (dkv.Key == 0L || dkv.Value <= 0.001f) continue;
                        float enc = fab.DedicatedFwLiveEncGbps.TryGetValue(dkv.Key, out float eVal) ? eVal : 0f;
                        sb.AppendLine(string.Format(inv, "FDTL|{0}|{1}|{2:R}|{3:R}", b.ScopeId, dkv.Key, dkv.Value, enc));
                    }
                }
            }

            if (!string.IsNullOrEmpty(MsrHypervisorContext.LegacyRdMigrationNotice))
                sb.AppendLine($"MIGR|{Esc(MsrHypervisorContext.LegacyRdMigrationNotice)}");

            MsrResearchEngine.AppendNetworkTelemetryLines(sb);
            return sb.ToString();
        }

        private static void AppendCoreSerializedLines(StringBuilder sb)
        {
            var inv = CultureInfo.InvariantCulture;
            sb.AppendLine($"V7|{MsrHypervisorContext.AccountCredits}|{MsrHypervisorContext.NextOfferId}|{MsrHypervisorContext.NextContractId}|{MsrHypervisorContext.NextVmId}|{MsrHypervisorContext.NextOrderId}|{MsrHypervisorContext.NextTunnelCreatedOrder}");
            sb.AppendLine(string.Format(inv, "MKT|{0:R}|{1}|{2:R}|{3}",
                MsrGlobalMarketEngine.WorldCalendarSeconds,
                MsrGlobalMarketEngine.WorldMarketSeed,
                MsrGlobalMarketEngine.NextEventTimerSec,
                MsrGlobalMarketEngine.LastHistorySampleHalfDay));
            for (int e = 0; e < MsrGlobalMarketEngine.ActiveEvents.Count; e++)
            {
                MsrActiveMarketEvent ev = MsrGlobalMarketEngine.ActiveEvents[e];
                if (ev == null || ev.RemainingSec <= 0f) continue;
                sb.AppendLine(string.Format(inv, "MKTE|{0}|{1:R}|{2:R}",
                    ev.CatalogId, ev.RemainingSec, ev.TotalDurationSec));
            }

            for (int i = 0; i < MsrHypervisorContext.Reputations.Length; i++)
                sb.AppendLine($"REP|{i}|{MsrHypervisorContext.Reputations[i].Xp}|{MsrHypervisorContext.Reputations[i].CompletedContracts}");

            sb.AppendLine(string.Format(inv, "TBRD|{0:R}", MsrHypervisorContext.NextTenderArrivalSec));

            for (int i = 0; i < MsrHypervisorContext.AvailableOffers.Count; i++)
            {
                MsrContractOffer o = MsrHypervisorContext.AvailableOffers[i];
                sb.AppendLine(string.Format(inv,
                    "OFF|{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}|{8}|{9}|{10:R}|{11:R}|{12:R}|{13}|{14}|{15}|{16}|{17:R}|{18:R}|{19:R}|{20}|{21}|{22}|{23}|{24:R}|{25:R}|{26:R}|{27:R}|{28:R}|{29}|{30}|{31}|{32}|{33}|{34}|{35}|{36}|{37:R}|{38:R}|{39}|{40}|{41}|{42:R}|{43}|{44}|{45}|{46}|{47}|{48}|{49}|{50:R}|{51:R}|{52:R}",
                    o.OfferId, Esc(o.ClientName), Esc(o.Title), Esc(o.VmPrefix), (int)o.Path, (int)o.Mode, o.Tier,
                    o.MinVms, o.StartVms, o.MaxVms,
                    o.MinExtraStorageTb, o.StartExtraStorageTb, o.MaxExtraStorageTb,
                    o.VmCpuCores, o.VmRamGb, o.VmGpuCores, o.VmGpuVramGb,
                    o.VmStorageTb, o.VmStorageIoGbps, o.VmWanGbps,
                    o.MinWanTier, o.RequiresPinFirewall ? 1 : 0, o.RequiresBlackBoxL2 ? 1 : 0, o.StrictZeroThrottle ? 1 : 0,
                    o.InitialDownloadGb, o.ExpansionVmDownloadGb, o.UploadResultGb,
                    o.BatchComputeWorkUnits, o.BatchDeadlineSeconds,
                    o.PayoutPerCycle, o.ReputationReward,
                    (int)o.Size, o.MinGroupComputeHosts, o.MinGroupCpuCores, o.MinGroupRamGb,
                    o.MinGroupGpuCores, o.MinGroupGpuVramGb, o.MinGroupStorageTb, o.MinGroupStorageIoGbps,
                    o.MaxGroupOvercommitRatio, (int)o.DiurnalProfile,
                    o.BatchForbidInterruptions ? 1 : 0, o.BatchDeadlineMargin,
                    o.TermDays, (int)o.BillingCadence,
                    (int)o.Faction, Esc(o.BlueprintId), Esc(o.StoryChapterId), o.StoryStage, Esc(o.StoryBrief),
                    o.RemainingWindowSec, o.TotalWindowSec, o.AgeOnBoardSec));
            }

            for (int i = 0; i < MsrHypervisorContext.ActiveContracts.Count; i++)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[i];
                MsrTelemetryWireCodec.AppendContractLine(sb, c);

                for (int ei = 0; ei < c.VolumeExtents.Count; ei++)
                {
                    MsrVolumeExtent ext = c.VolumeExtents[ei];
                    sb.AppendFormat(inv, "SVOL|{0}|0|{1}|{2}|{3:R}|{4}|{5}|{6:R}|{7:R}|{8}|{9:R}|{10}|{11}|{12}|{13}|{14}|{15}|{16:R}|{17:R}|{18:R}|{19:R}",
                        c.ContractId, ext.StorageRefId, ext.BayMask, ext.ShareWeight,
                        ext.MovingToStorageRefId, ext.MovingToBayMask, ext.MoveDoneGb, ext.MoveTotalGb,
                        ext.NeedsResync ? 1 : 0, ext.LastMoveRateGBps, ext.IsBackgroundDrsMove ? 1 : 0,
                        ext.Replica1StorageRefId, ext.Replica2StorageRefId, ext.Replica1BayMask, ext.Replica2BayMask,
                        ext.ReplicaFlags, ext.PrimaryDirtyGb, ext.Replica1DirtyGb, ext.Replica2DirtyGb, ext.OutageGraceSec);
                    sb.AppendLine();
                }
                for (int ei = 0; ei < c.MigrationDestExtents.Count; ei++)
                {
                    MsrVolumeExtent ext = c.MigrationDestExtents[ei];
                    sb.AppendFormat(inv, "SVOL|{0}|1|{1}|{2}|{3:R}|{4}|{5}|{6:R}|{7:R}|{8}|{9:R}|{10}|{11}|{12}|{13}|{14}|{15}|{16:R}|{17:R}|{18:R}|{19:R}",
                        c.ContractId, ext.StorageRefId, ext.BayMask, ext.ShareWeight,
                        ext.MovingToStorageRefId, ext.MovingToBayMask, ext.MoveDoneGb, ext.MoveTotalGb,
                        ext.NeedsResync ? 1 : 0, ext.LastMoveRateGBps, ext.IsBackgroundDrsMove ? 1 : 0,
                        ext.Replica1StorageRefId, ext.Replica2StorageRefId, ext.Replica1BayMask, ext.Replica2BayMask,
                        ext.ReplicaFlags, ext.PrimaryDirtyGb, ext.Replica1DirtyGb, ext.Replica2DirtyGb, ext.OutageGraceSec);
                    sb.AppendLine();
                }

                for (int v = 0; v < c.Vms.Count; v++)
                {
                    MsrVmInstance vm = c.Vms[v];
                    sb.AppendLine(string.Format(inv,
                        "VM|{0}|{1}|{2}|{3}|{4}|{5}|{6:R}|{7:R}|{8:R}|{9}|{10}|{11:R}|{12:R}|{13:R}|{14:R}|{15:R}|{16}|{17}|{18:R}",
                        vm.VmId, Esc(vm.Name), vm.CpuCores, vm.RamGb, vm.GpuCores, vm.GpuVramGb,
                        vm.StorageTb, vm.StorageIoGbps, vm.WanGbps, (int)vm.Status,
                        vm.HostComputeRefId, vm.DownloadTotalGb, vm.DownloadDoneGb,
                        vm.LifecycleProgress, vm.LifecycleDurationSec, vm.LiveStorageTb,
                        vm.IsHostPinned ? 1 : 0, vm.IsMaintenanceParked ? 1 : 0, vm.DirtyRecoveryRemainingSec));
                }

                if (c.PendingOrder != null)
                {
                    MsrChangeOrder ord = c.PendingOrder;
                    sb.AppendLine(string.Format(inv,
                        "ORD|{0}|{1}|{2:R}|{3}|{4:R}|{5:R}|{6}",
                        ord.OrderId, ord.DeltaVms, ord.DeltaExtraStorageTb, ord.DeltaPayoutPerCycle,
                        ord.ExpiresInSeconds, ord.TotalWindowSeconds, Esc(ord.Reason)));
                }
            }

            for (int i = 0; i < MsrHypervisorContext.RecentHistory.Count; i++)
            {
                MsrCompletedLogEntry h = MsrHypervisorContext.RecentHistory[i];
                sb.AppendLine(string.Format(inv,
                    "HIS|{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}",
                    h.ContractId, Esc(h.Title), Esc(h.ClientName), (int)h.Path,
                    h.Succeeded ? 1 : 0, h.TotalEarnedCredits, h.RepDelta, Esc(h.OutcomeNote)));
            }

            foreach (var kv in MsrHypervisorContext.ClusterConfigs)
            {
                MsrVeClusterConfig cfg = kv.Value;
                if (cfg == null) continue;
                sb.AppendLine(string.Format(inv, "CLST|{0}|{1}|{2}|{3:R}|{4}|{5}|{6}|{7}|{8}|{9}|{10}|{11}|{12}|{13}|{14}",
                    Esc(kv.Key),
                    MsrHypervisorContext.NormalizeOvercommitRatio(cfg.OvercommitRatio),
                    (int)cfg.PlacementPolicy,
                    MsrHypervisorContext.NormalizeSanThinRatio(cfg.SanThinRatio),
                    (int)cfg.HaPolicy,
                    (int)cfg.DrsMode,
                    (int)cfg.Role,
                    MsrHypervisorContext.NormalizeClusterColorIndex(cfg.ColorIndex),
                    (int)cfg.DefaultStoragePolicy,
                    (int)cfg.DefaultPoolVdevMode,
                    Esc(cfg.RdPreferredPool),
                    (int)cfg.DefaultPoolRedundancyMode,
                    Esc(cfg.DefaultPoolReplicaTarget),
                    MsrVeClusterConfig.NormalizeSnapshotRpoSeconds(cfg.DefaultPoolSnapshotRpoSeconds),
                    cfg.DefaultPoolAutoFailover ? 1 : 0));
                for (int pi = 0; pi < cfg.StoragePools.Count; pi++)
                {
                    MsrStoragePoolConfig sp = cfg.StoragePools[pi];
                    if (sp == null || string.IsNullOrEmpty(sp.PoolName)) continue;
                    sb.AppendLine(string.Format(inv, "SPOOL|{0}|{1}|{2}|{3}|{4}|{5}|{6}|{7}",
                        Esc(kv.Key), Esc(sp.PoolName), (int)sp.Policy, (int)sp.VdevMode,
                        (int)sp.RedundancyMode, Esc(sp.ReplicaTargetPoolName),
                        MsrVeClusterConfig.NormalizeSnapshotRpoSeconds(sp.SnapshotRpoSeconds),
                        sp.AutoFailoverEnabled ? 1 : 0));
                }
            }

            foreach (var kv in MsrHypervisorContext.SiteNetworkConfigs)
            {
                MsrSiteNetworkConfig siteCfg = kv.Value;
                if (siteCfg == null) continue;
                if (kv.Key > 0L && (siteCfg.SiteNumber > 0 || !string.IsNullOrEmpty(siteCfg.CustomSiteName)))
                {
                    sb.AppendLine(string.Format(inv, "SITE|{0}|{1}|{2}",
                        kv.Key, siteCfg.SiteNumber, Esc(siteCfg.CustomSiteName)));
                }
                for (int vi = 0; vi < siteCfg.Vlans.Count; vi++)
                {
                    MsrVlanConfig vlan = siteCfg.Vlans[vi];
                    if (vlan == null) continue;
                    sb.AppendLine(string.Format(inv, "SVLAN|{0}|{1}|{2}|{3}|{4}|{5}",
                        kv.Key, vlan.VlanId, Esc(vlan.Name), (int)vlan.RoutingMode, (int)vlan.TenancyMode, vlan.WanQosCapPct));
                }
                if (kv.Key > 0L && siteCfg.RackOrder.Count > 0)
                {
                    sb.Append("RORD|");
                    sb.Append(kv.Key.ToString(inv));
                    sb.Append('|');
                    for (int ri = 0; ri < siteCfg.RackOrder.Count; ri++)
                    {
                        if (ri > 0) sb.Append(',');
                        sb.Append(siteCfg.RackOrder[ri].ToString(inv));
                    }
                    sb.AppendLine();
                }
                if (kv.Key > 0L && siteCfg.IgnoredSatelliteDishRefIds.Count > 0)
                {
                    sb.Append("SATG|");
                    sb.Append(kv.Key.ToString(inv));
                    sb.Append('|');
                    for (int di = 0; di < siteCfg.IgnoredSatelliteDishRefIds.Count; di++)
                    {
                        if (di > 0) sb.Append(',');
                        sb.Append(siteCfg.IgnoredSatelliteDishRefIds[di].ToString(inv));
                    }
                    sb.AppendLine();
                }
                if (kv.Key > 0L && siteCfg.AlmanacExpiresAtCalendarSec > 0.0)
                {
                    sb.AppendLine(string.Format(inv, "SATL|{0}|{1:R}", kv.Key, siteCfg.AlmanacExpiresAtCalendarSec));
                }
                if (kv.Key > 0L && siteCfg.ServerAccessPinByUnitId.Count > 0)
                {
                    foreach (var pkv in siteCfg.ServerAccessPinByUnitId)
                    {
                        if (pkv.Key != 0L && pkv.Value != 0L)
                            sb.AppendLine(string.Format(inv, "APIN|{0}|{1}|{2}", kv.Key, pkv.Key, pkv.Value));
                    }
                }
                if (kv.Key > 0L && siteCfg.DualHomedServerIds.Count > 0)
                {
                    sb.Append("ADHA|");
                    sb.Append(kv.Key.ToString(inv));
                    sb.Append('|');
                    bool firstDh = true;
                    foreach (long dhid in siteCfg.DualHomedServerIds)
                    {
                        if (dhid == 0L) continue;
                        if (!firstDh) sb.Append(',');
                        sb.Append(dhid.ToString(inv));
                        firstDh = false;
                    }
                    sb.AppendLine();
                }
            }

            for (int ti = 0; ti < MsrHypervisorContext.SiteTunnels.Count; ti++)
            {
                MsrSiteTunnelRecord t = MsrHypervisorContext.SiteTunnels[ti];
                if (t == null || t.FirewallARefId == 0L || t.FirewallBRefId == 0L) continue;
                sb.AppendLine(string.Format(inv, "TUN|{0}|{1}|{2}|{3}|{4}",
                    t.FirewallARefId, t.EpochA, t.FirewallBRefId, t.EpochB, t.CreatedOrder));
            }

            foreach (var kv in MsrHypervisorContext.MaintenanceHosts)
            {
                MsrHostMaintenanceRecord m = kv.Value;
                if (m == null || m.HostRefId == 0L || m.State == MsrHostMaintenanceState.Active) continue;
                sb.AppendLine(string.Format(inv, "MAINT|{0}|{1}|{2:R}|{3:R}",
                    m.HostRefId, (int)m.State, m.DrainElapsedSec, m.DrainDurationSec));
            }

            foreach (var kv in MsrHypervisorContext.HostAffinityByRefId)
            {
                if (kv.Key == 0L || kv.Value == MsrHostAffinityRole.Any) continue;
                sb.AppendLine(string.Format(inv, "HAFF|{0}|{1}", kv.Key, (int)kv.Value));
            }

            if (MsrHypervisorContext.OnboardingDismissed)
                sb.AppendLine("ONBD|1");

            foreach (var kv in MsrHypervisorContext.StorageArraysByRefId)
            {
                MsrStorageArrayState arr = kv.Value;
                if (arr == null || arr.StorageRefId == 0L) continue;
                sb.AppendFormat(inv, "SARR|{0}|{1}|{2}|{3}|",
                    arr.StorageRefId, (int)arr.Mode, (int)arr.SpareBayIndex, (int)arr.MemberCount);
                for (int bi = 0; bi < 8; bi++)
                {
                    if (bi > 0) sb.Append(',');
                    sb.Append(arr.LogicalMemberBays[bi].ToString(inv));
                }
                sb.Append('|');
                for (int bi = 0; bi < 8; bi++)
                {
                    if (bi > 0) sb.Append(',');
                    sb.Append(arr.LastKnownMemberTiers[bi].ToString(inv));
                }
                sb.AppendFormat(inv, "|{0}|{1}|{2}|{3:R}|{4:R}|{5}|{6}|{7}|{8}|{9}",
                    (int)arr.EvictedFailedBayMask,
                    (int)arr.RebuildingBayIndex, arr.RebuildingDriveRefId,
                    arr.RebuildDoneGb, arr.RebuildTotalGb,
                    arr.IsProactiveRebuild ? 1 : 0, arr.AutoAssignReplacementAsSpare ? 1 : 0,
                    Esc(arr.PoolName),
                    arr.HasPendingPoolMove ? 1 : 0,
                    Esc(arr.PendingPoolMoveTarget));
                sb.AppendLine();
            }

            foreach (var kv in MsrHypervisorContext.RdVolumeExtentsByGroup)
            {
                List<MsrVolumeExtent> rlist = kv.Value;
                if (rlist == null || rlist.Count == 0) continue;
                for (int ei = 0; ei < rlist.Count; ei++)
                {
                    MsrVolumeExtent ext = rlist[ei];
                    sb.AppendFormat(inv, "RVOL|{0}|{1}|{2}|{3:R}|{4}|{5}|{6:R}|{7:R}|{8:R}|{9}|{10}|{11}|{12}|{13}|{14}|{15:R}|{16:R}|{17:R}|{18:R}",
                        Esc(kv.Key), ext.StorageRefId, ext.BayMask, ext.ShareWeight,
                        ext.MovingToStorageRefId, ext.MovingToBayMask, ext.MoveDoneGb, ext.MoveTotalGb,
                        ext.LastMoveRateGBps, ext.IsBackgroundDrsMove ? 1 : 0,
                        ext.Replica1StorageRefId, ext.Replica2StorageRefId, ext.Replica1BayMask, ext.Replica2BayMask,
                        ext.ReplicaFlags, ext.PrimaryDirtyGb, ext.Replica1DirtyGb, ext.Replica2DirtyGb, ext.OutageGraceSec);
                    sb.AppendLine();
                }
            }

            foreach (var kv in MsrHypervisorContext.ZpoolReplicationStates)
            {
                MsrZpoolReplicationState st = kv.Value;
                if (st == null || string.IsNullOrEmpty(st.GroupName)) continue;
                string grpKey = MsrHypervisorContext.MakeScopedGroupKey(st.ScopeId, st.GroupName);
                sb.AppendLine(string.Format(inv, "ZREP|{0}|{1}|{2}|{3}|{4:R}|{5:R}|{6:R}|{7:R}|{8:R}|{9:R}|{10}|{11:R}",
                    Esc(grpKey), Esc(st.PrimaryPoolName), Esc(st.ReplicaPoolName),
                    st.HasValidSnapshot ? 1 : 0, st.SeedDoneGb, st.SeedTotalGb, st.DirtyDeltaGb + st.SnapshotSendRemainingGb,
                    st.SecondsSinceLastSnapshot, st.PrimaryOfflineSeconds, st.LastReplRateGBps,
                    st.IsPausedStale ? 1 : 0, st.ReservedReplicaTb));
            }

            MsrResearchEngine.AppendSerializedLines(sb);
            MsrTradingEngine.AppendSerializedLines(sb);
            MsrStoryArcService.AppendSerializedLines(sb);
        }

        public static void ImportSerializedState(string payload)
        {
            if (string.IsNullOrWhiteSpace(payload)) return;
            try
            {
                MsrHypervisorContext.ResetAll();
                MsrHypervisorContext.WorldLoadGraceRemainingSec = 3.0f;
                string[] lines = payload.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                ImportCoreSerializedLines(lines, allowTelemetry: false);

                UpgradeLegacyVmNames();
                MsrResearchEngine.RefreshAllElectronicsPrinters();
                MsrContractCommandService.EnsureOffersPopulated();
                MsrHypervisorContext.StateRevision++;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ModularServerRack] Failed to import simulation state (starting clean): {ex.Message}");
                MsrHypervisorContext.ResetAll();
                MsrContractCommandService.EnsureOffersPopulated();
            }
        }

        public static void ImportNetworkSyncState(string payload)
        {
            if (GameManager.RunSimulation || string.IsNullOrWhiteSpace(payload)) return;
            try
            {
                int prevUnlockedMask = MsrResearchEngine.GetUnlockedBitmask();
                string prevBanner = MsrResearchEngine.LastUnlockBanner;
                float prevBannerExp = MsrResearchEngine.LastUnlockBannerExpireTime;

                MsrHypervisorContext.SwapUnitLedBuffers();
                MsrHypervisorContext.ResetStateInternal(preservePrevLedsAndBeacon: true);
                MsrResearchEngine.ResetForNetworkSync();
                MsrResearchEngine.ClearTransientTelemetryForSync();
                MsrTradingEngine.ResetAll();
                MsrStoryArcService.ResetWorldProgress();

                string[] lines = payload.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                ImportCoreSerializedLines(lines, allowTelemetry: true);

                for (int ci = 0; ci < MsrHypervisorContext.ActiveContracts.Count; ci++)
                {
                    var vms = MsrHypervisorContext.ActiveContracts[ci].Vms;
                    for (int vi = 0; vi < vms.Count; vi++)
                    {
                        MsrVmInstance vm = vms[vi];
                        if (vm.HostComputeRefId == 0L) continue;
                        if (!MsrHypervisorContext.VmsByHostRefId.TryGetValue(vm.HostComputeRefId, out var hList))
                        {
                            hList = MsrHypervisorContext.RentVmHostList();
                            MsrHypervisorContext.VmsByHostRefId[vm.HostComputeRefId] = hList;
                        }
                        hList.Add(vm);
                    }
                }

                UpgradeLegacyVmNames();
                int newUnlockedMask = MsrResearchEngine.GetUnlockedBitmask();
                if (newUnlockedMask != prevUnlockedMask)
                {
                    MsrResearchEngine.RefreshAllElectronicsPrinters();
                    MsrResearchEngine.ApplyClientUnlockDiff(prevUnlockedMask, newUnlockedMask);
                }
                else if (!string.IsNullOrEmpty(prevBanner) && Time.unscaledTime < prevBannerExp)
                {
                    MsrResearchEngine.RestoreBannerIfActive(prevBanner, prevBannerExp);
                }

                foreach (MsrRack12U rack in MsrRack12U.ActiveRacks)
                {
                    if (rack == null || rack.IsBeingDestroyed || rack.IsCursor) continue;
                    var structs = rack.RailBoard?.Structures;
                    if (structs == null) continue;
                    bool rackOnline = rack.IsEffectivelyOnline;
                    bool anyStorMirrorChanged = false;
                    bool markLedsDirty = false;
                    for (int i = 0; i < structs.Count; i++)
                    {
                        if (!(structs[i] is MsrRackUnit u) || u.IsBeingDestroyed) continue;
                        if (u is MsrStorageServer storSrv)
                        {
                            MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(storSrv.ReferenceId);
                            if (arr != null)
                                HydrateClientArrayDerivedFields(storSrv, arr);
                            MsrStorageUnitArrayMirror newMirror = arr != null ? arr.BuildMirror() : default;
                            if (!storSrv.ArrayMirror.EqualsMirror(in newMirror))
                            {
                                storSrv.ArrayMirror = newMirror;
                                storSrv.InvalidateCapacityCache();
                                storSrv.RefreshDriveFaultVisuals(rackOnline);
                                anyStorMirrorChanged = true;
                            }
                        }
                        if (!markLedsDirty)
                        {
                            byte curF = MsrHypervisorContext.GetUnitLedFlags(u.ReferenceId);
                            byte prevF = MsrHypervisorContext.PrevUnitLedFlagsByRefId.TryGetValue(u.ReferenceId, out byte pf) ? pf : (byte)0;
                            if (curF != prevF)
                            {
                                markLedsDirty = true;
                            }
                            else if (u is IMsrComputeHostContainer container)
                            {
                                _syncBladeScratch.Clear();
                                container.CollectComputeHosts(_syncBladeScratch);
                                for (int b = 0; b < _syncBladeScratch.Count; b++)
                                {
                                    long bid = _syncBladeScratch[b].HostRefId;
                                    byte bCur = MsrHypervisorContext.GetUnitLedFlags(bid);
                                    byte bPrev = MsrHypervisorContext.PrevUnitLedFlagsByRefId.TryGetValue(bid, out byte bpf) ? bpf : (byte)0;
                                    if (bCur != bPrev) { markLedsDirty = true; break; }
                                }
                            }
                        }
                    }
                    if (anyStorMirrorChanged)
                    {
                        rack.RefreshStorageRebuildFlag();
                        rack.MarkLedsDirty();
                        MsrRack12U.BumpHardwareRevision();
                    }
                    else if (markLedsDirty)
                    {
                        rack.MarkLedsDirty();
                    }
                }

                HydrateClientArrayVolumeAllocations();
                MsrHypervisorContext.StateRevision++;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ModularServerRack] Failed to import network sync state: {ex.Message}");
            }
        }

        private static void ImportCoreSerializedLines(string[] lines, bool allowTelemetry)
        {
            bool legacyV1Payouts = false;
            bool isPreV3Save = false;
            bool isPreV4Save = false;
            bool isPreV5Save = false;
            bool isPreV6Save = false;
            bool isPreV7Save = false;
            bool sawMktLine = false;
            bool sawMkthLine = false;
            bool sawAnyStorageArrayMeta = false;
            if (allowTelemetry)
            {
                MsrGlobalMarketEngine.ActiveEvents.Clear();
                MsrHypervisorContext.SyncedFabricTelemetryByScopeId.Clear();
            }

            MsrActiveContract curContract = null;
            Dictionary<int, MsrActiveContract> contractById = allowTelemetry
                ? new Dictionary<int, MsrActiveContract>()
                : null;

            for (int i = 0; i < lines.Length; i++)
            {
                string[] p = lines[i].Split('|');
                if (p.Length < 2) continue;

                switch (p[0])
                {
                    case "V1":
                        legacyV1Payouts = true;
                        isPreV3Save = true;
                        isPreV4Save = true;
                        goto case "V4";

                    case "V2":
                        isPreV3Save = true;
                        isPreV4Save = true;
                        goto case "V4";

                    case "V3":
                        isPreV4Save = true;
                        goto case "V4";

                    case "V4":
                        isPreV5Save = true;
                        goto case "V5";

                    case "V5":
                        isPreV6Save = true;
                        goto case "V6";

                    case "V6":
                        isPreV7Save = true;
                        goto case "V7";

                    case "V7":
                        if (p.Length >= 6)
                        {
                            MsrHypervisorContext.AccountCredits = ParseLong(p[1]);
                            MsrHypervisorContext.NextOfferId = Math.Max(100, ParseInt(p[2], 100));
                            MsrHypervisorContext.NextContractId = Math.Max(1, ParseInt(p[3], 1));
                            MsrHypervisorContext.NextVmId = Math.Max(1, ParseInt(p[4], 1));
                            MsrHypervisorContext.NextOrderId = Math.Max(1, ParseInt(p[5], 1));
                            if (p.Length >= 7)
                                MsrHypervisorContext.NextTunnelCreatedOrder = Math.Max(1, ParseInt(p[6], 1));
                        }
                        break;

                    case "MKT":
                        if (p.Length >= 5)
                        {
                            sawMktLine = true;
                            MsrGlobalMarketEngine.WorldCalendarSeconds = Math.Max(0.0, ParseDouble(p[1]));
                            MsrGlobalMarketEngine.WorldMarketSeed = Math.Max(1, ParseInt(p[2], 42421));
                            MsrGlobalMarketEngine.NextEventTimerSec = Math.Max(60f, ParseFloat(p[3], 3600f));
                            MsrGlobalMarketEngine.LastHistorySampleHalfDay = Math.Max(0L, ParseLong(p[4]));
                        }
                        break;

                    case "MKTE":
                        if (p.Length >= 4)
                        {
                            int catId = ParseInt(p[1], -1);
                            float remSec = ParseFloat(p[2]);
                            float totSec = ParseFloat(p[3], MsrCalendarAndMarketMath.ContractDaySeconds * 4f);
                            if (catId >= 0 && catId < MsrGlobalMarketEngine.EventCatalog.Length && remSec > 0.1f)
                            {
                                MsrGlobalMarketEngine.ActiveEvents.Add(new MsrActiveMarketEvent
                                {
                                    CatalogId = catId,
                                    RemainingSec = remSec,
                                    TotalDurationSec = Math.Max(remSec, totSec)
                                });
                            }
                        }
                        break;

                    case "MKTH":
                        if (MsrGlobalMarketEngine.ImportHistoryLine(p))
                            sawMkthLine = true;
                        break;

                    case "REP":
                        if (p.Length >= 4)
                        {
                            int idx = ParseInt(p[1], -1);
                            if (idx >= 0 && idx < MsrHypervisorContext.Reputations.Length)
                            {
                                MsrHypervisorContext.Reputations[idx].Xp = Mathf.Clamp(ParseInt(p[2]), 0, MsrPathReputation.MaxXp);
                                MsrHypervisorContext.Reputations[idx].CompletedContracts = Math.Max(0, ParseInt(p[3]));
                            }
                        }
                        break;

                    case "OFF":
                        if (p.Length >= 32)
                        {
                            int offId = ParseInt(p[1]);
                            var offPath = (MsrHostingPathKind)Mathf.Clamp(ParseInt(p[5]), 0, 7);
                            var offMode = (MsrWorkloadMode)Mathf.Clamp(ParseInt(p[6]), 0, 1);
                            int offTier = Mathf.Clamp(ParseInt(p[7], 1), 1, 4);
                            int vmGpuCores = isPreV4Save
                                ? MsrHardwareSpecs.MigrateLegacyTflopsToGpuCores(ParseFloat(p[16]), offTier)
                                : ParseInt(p[16]);
                            int minGrpGpuCores = p.Length >= 37
                                ? (isPreV4Save
                                    ? MsrHardwareSpecs.MigrateLegacyTflopsToGpuCores(ParseFloat(p[36]), offTier)
                                    : ParseInt(p[36]))
                                : 0;
                            var offSize = p.Length >= 33
                                ? (MsrContractSize)Mathf.Clamp(ParseInt(p[32]), 0, 3)
                                : MsrContractGenerator.InferSizeFromVmCount(Math.Max(1, ParseInt(p[9], 1)), Math.Max(1, ParseInt(p[10], 1)));
                            int offTermDays = p.Length >= 45
                                ? (offMode == MsrWorkloadMode.SlaContinuous ? MsrCalendarAndMarketMath.ClampTermDays(ParseInt(p[44])) : 0)
                                : (offMode == MsrWorkloadMode.SlaContinuous ? MsrCalendarAndMarketMath.InferLegacyTermDays(offTier, offSize, offId) : 0);
                            var offCadence = p.Length >= 46
                                ? (MsrBillingCadence)Mathf.Clamp(ParseInt(p[45]), 0, 2)
                                : MsrCalendarAndMarketMath.ResolveBillingCadence(offTermDays);
                            MsrHypervisorContext.AvailableOffers.Add(new MsrContractOffer
                            {
                                OfferId = offId,
                                ClientName = Unesc(p[2]),
                                Title = Unesc(p[3]),
                                VmPrefix = Unesc(p[4]),
                                Path = offPath,
                                Mode = offMode,
                                Tier = offTier,
                                MinVms = Math.Max(1, ParseInt(p[8], 1)),
                                StartVms = Math.Max(1, ParseInt(p[9], 1)),
                                MaxVms = Math.Max(1, ParseInt(p[10], 1)),
                                MinExtraStorageTb = ParseFloat(p[11]),
                                StartExtraStorageTb = ParseFloat(p[12]),
                                MaxExtraStorageTb = ParseFloat(p[13]),
                                VmCpuCores = ParseInt(p[14], 4),
                                VmRamGb = ParseInt(p[15], 8),
                                VmGpuCores = vmGpuCores,
                                VmGpuVramGb = ParseInt(p[17]),
                                VmStorageTb = ParseFloat(p[18], 1f),
                                VmStorageIoGbps = ParseFloat(p[19], 0.5f),
                                VmWanGbps = ParseFloat(p[20]),
                                MinWanTier = ParseInt(p[21]),
                                RequiresPinFirewall = ParseInt(p[22]) != 0,
                                RequiresBlackBoxL2 = ParseInt(p[23]) != 0,
                                StrictZeroThrottle = ParseInt(p[24]) != 0,
                                InitialDownloadGb = ParseFloat(p[25], 4f),
                                ExpansionVmDownloadGb = ParseFloat(p[26], 1.5f),
                                UploadResultGb = ParseFloat(p[27]),
                                BatchComputeWorkUnits = ParseFloat(p[28]),
                                BatchDeadlineSeconds = ParseFloat(p[29]),
                                PayoutPerCycle = ParseInt(p[30], 250),
                                ReputationReward = ParseInt(p[31], 25),
                                Size = offSize,
                                MinGroupComputeHosts = p.Length >= 34 ? ParseInt(p[33]) : 0,
                                MinGroupCpuCores = p.Length >= 35 ? ParseInt(p[34]) : 0,
                                MinGroupRamGb = p.Length >= 36 ? ParseInt(p[35]) : 0,
                                MinGroupGpuCores = minGrpGpuCores,
                                MinGroupGpuVramGb = p.Length >= 38 ? ParseInt(p[37]) : 0,
                                MinGroupStorageTb = p.Length >= 39 ? ParseFloat(p[38]) : 0f,
                                MinGroupStorageIoGbps = p.Length >= 40 ? ParseFloat(p[39]) : 0f,
                                MaxGroupOvercommitRatio = p.Length >= 41 ? ParseInt(p[40]) : 0,
                                DiurnalProfile = p.Length >= 42
                                    ? (MsrDiurnalProfile)Mathf.Clamp(ParseInt(p[41]), 0, 2)
                                    : MsrLivingVmSim.InferDefaultDiurnalProfile(offPath, offMode, offId),
                                BatchForbidInterruptions = p.Length >= 44 && ParseInt(p[42]) != 0,
                                BatchDeadlineMargin = p.Length >= 44 ? Math.Max(1.05f, ParseFloat(p[43], 1.35f)) : 1.35f,
                                TermDays = offTermDays,
                                BillingCadence = offCadence,
                                Faction = p.Length >= 47
                                    ? (MsrFactionId)Mathf.Clamp(ParseInt(p[46]), 0, MsrFactionCatalog.FactionCount)
                                    : MsrFactionCatalog.ResolveFaction(MsrFactionId.None, Unesc(p[2]), offPath),
                                BlueprintId = p.Length >= 48 ? Unesc(p[47]) : string.Empty,
                                StoryChapterId = p.Length >= 49 ? Unesc(p[48]) : string.Empty,
                                StoryStage = p.Length >= 50 ? Math.Max(0, ParseInt(p[49])) : 0,
                                StoryBrief = p.Length >= 51 ? Unesc(p[50]) : string.Empty,
                                RemainingWindowSec = p.Length >= 52 ? Math.Max(0f, ParseFloat(p[51])) : 0f,
                                TotalWindowSec = p.Length >= 53 ? Math.Max(0f, ParseFloat(p[52])) : 0f,
                                AgeOnBoardSec = p.Length >= 54 ? Math.Max(0f, ParseFloat(p[53])) : 200f
                            });
                        }
                        break;

                    case "CON":
                        if (MsrTelemetryWireCodec.TryParseContractLine(p, isPreV4Save, isPreV6Save, out curContract))
                        {
                            MsrHypervisorContext.ActiveContracts.Add(curContract);
                            if (contractById != null)
                                contractById[curContract.ContractId] = curContract;
                        }
                        break;

                    case "VM":
                        if (curContract != null && p.Length >= 14)
                        {
                            int vmGpuCores = isPreV4Save
                                ? MsrHardwareSpecs.MigrateLegacyTflopsToGpuCores(ParseFloat(p[5]), curContract.Tier)
                                : ParseInt(p[5]);
                            curContract.Vms.Add(new MsrVmInstance
                            {
                                VmId = ParseInt(p[1]),
                                Name = Unesc(p[2]),
                                CpuCores = ParseInt(p[3], 4),
                                RamGb = ParseInt(p[4], 8),
                                GpuCores = vmGpuCores,
                                GpuVramGb = ParseInt(p[6]),
                                StorageTb = ParseFloat(p[7], 1f),
                                StorageIoGbps = ParseFloat(p[8], 0.5f),
                                WanGbps = ParseFloat(p[9]),
                                Status = (MsrVmStatus)Mathf.Clamp(ParseInt(p[10]), 0, 6),
                                HostComputeRefId = ParseLong(p[11]),
                                DownloadTotalGb = ParseFloat(p[12]),
                                DownloadDoneGb = ParseFloat(p[13]),
                                LifecycleProgress = p.Length >= 15 ? ParseFloat(p[14]) : 0f,
                                LifecycleDurationSec = p.Length >= 16 ? ParseFloat(p[15], 3.5f) : 3.5f,
                                LiveStorageTb = p.Length >= 17 ? Math.Max(0f, ParseFloat(p[16])) : 0f,
                                IsHostPinned = p.Length >= 18 && ParseInt(p[17]) != 0,
                                IsMaintenanceParked = p.Length >= 19 && ParseInt(p[18]) != 0,
                                DirtyRecoveryRemainingSec = p.Length >= 20 ? Math.Max(0f, ParseFloat(p[19])) : 0f
                            });
                        }
                        break;

                    case "ORD":
                        if (curContract != null && p.Length >= 8)
                        {
                            curContract.PendingOrder = new MsrChangeOrder
                            {
                                OrderId = ParseInt(p[1]),
                                DeltaVms = ParseInt(p[2]),
                                DeltaExtraStorageTb = ParseFloat(p[3]),
                                DeltaPayoutPerCycle = ParseInt(p[4]),
                                ExpiresInSeconds = ParseFloat(p[5], 120f),
                                TotalWindowSeconds = ParseFloat(p[6], 240f),
                                Reason = Unesc(p[7])
                            };
                        }
                        break;

                    case "HIS":
                        if (p.Length >= 9)
                        {
                            MsrHypervisorContext.RecentHistory.Add(new MsrCompletedLogEntry
                            {
                                ContractId = ParseInt(p[1]),
                                Title = Unesc(p[2]),
                                ClientName = Unesc(p[3]),
                                Path = (MsrHostingPathKind)Mathf.Clamp(ParseInt(p[4]), 0, 7),
                                Succeeded = ParseInt(p[5]) != 0,
                                TotalEarnedCredits = ParseLong(p[6]),
                                RepDelta = ParseInt(p[7]),
                                OutcomeNote = Unesc(p[8])
                            });
                        }
                        break;

                    case "GOVC":
                        if (p.Length >= 3 && MsrHypervisorContext.TryParseScopedGroupKey(Unesc(p[1]), out long govcScope, out string govcGrp))
                        {
                            MsrVeClusterConfig cfg = MsrHypervisorContext.GetOrCreateClusterConfig(govcScope, govcGrp, allowAutoDrsDefault: false);
                            if (cfg != null) cfg.OvercommitRatio = MsrHypervisorContext.NormalizeOvercommitRatio(ParseInt(p[2], MsrHypervisorEngine.DefaultOvercommitRatio));
                        }
                        break;

                    case "GPOL":
                        if (p.Length >= 3 && MsrHypervisorContext.TryParseScopedGroupKey(Unesc(p[1]), out long gpolScope, out string gpolGrp))
                        {
                            MsrVeClusterConfig cfg = MsrHypervisorContext.GetOrCreateClusterConfig(gpolScope, gpolGrp, allowAutoDrsDefault: false);
                            if (cfg != null) cfg.PlacementPolicy = MsrHypervisorContext.NormalizePlacementPolicy(ParseInt(p[2], (int)MsrHypervisorEngine.DefaultPlacementPolicy));
                        }
                        break;

                    case "GTHN":
                        if (p.Length >= 3 && MsrHypervisorContext.TryParseScopedGroupKey(Unesc(p[1]), out long gthnScope, out string gthnGrp))
                        {
                            MsrVeClusterConfig cfg = MsrHypervisorContext.GetOrCreateClusterConfig(gthnScope, gthnGrp, allowAutoDrsDefault: false);
                            if (cfg != null) cfg.SanThinRatio = MsrHypervisorContext.NormalizeSanThinRatio(ParseFloat(p[2], MsrHypervisorEngine.DefaultSanThinRatio));
                        }
                        break;

                    case "CLST":
                        if (p.Length >= 7 && MsrHypervisorContext.TryParseScopedGroupKey(Unesc(p[1]), out long clstScope, out string clstName))
                        {
                            MsrVeClusterConfig cfg = MsrHypervisorContext.GetOrCreateClusterConfig(clstScope, clstName, allowAutoDrsDefault: false);
                            if (cfg != null)
                            {
                                cfg.OvercommitRatio = MsrHypervisorContext.NormalizeOvercommitRatio(ParseInt(p[2], MsrHypervisorEngine.DefaultOvercommitRatio));
                                cfg.PlacementPolicy = MsrHypervisorContext.NormalizePlacementPolicy(ParseInt(p[3], (int)MsrHypervisorEngine.DefaultPlacementPolicy));
                                cfg.SanThinRatio = MsrHypervisorContext.NormalizeSanThinRatio(ParseFloat(p[4], MsrHypervisorEngine.DefaultSanThinRatio));
                                cfg.HaPolicy = (MsrClusterHaPolicy)Mathf.Clamp(ParseInt(p[5], (int)MsrClusterHaPolicy.AutoQuorum), 0, 1);
                                cfg.DrsMode = (MsrClusterDrsMode)Mathf.Clamp(ParseInt(p[6], (int)MsrClusterDrsMode.Manual), 0, 1);
                                cfg.Role = (p.Length >= 8 && ParseInt(p[7]) == (int)MsrClusterRole.ResearchLab)
                                    ? MsrClusterRole.ResearchLab
                                    : MsrClusterRole.Production;
                                cfg.ColorIndex = p.Length >= 9
                                    ? MsrHypervisorContext.NormalizeClusterColorIndex(ParseInt(p[8], -1))
                                    : -1;
                                cfg.DefaultStoragePolicy = MsrPlacementPolicy.Balanced;
                                if (p.Length >= 11)
                                {
                                    sawAnyStorageArrayMeta = true;
                                    cfg.DefaultPoolVdevMode = (MsrRaidMode)Mathf.Clamp(ParseInt(p[10], (int)MsrRaidMode.Raid5), 0, 3);
                                }
                                else
                                {
                                    // Pre-ZFS v0.9.0 save: preserve 100% raw capacity (Stripe/JBOD) so existing saves don't silently shrink usable TB on Tick 1!
                                    cfg.DefaultPoolVdevMode = MsrRaidMode.Jbod;
                                }
                                cfg.RdPreferredPool = p.Length >= 12
                                    ? MsrStorageArrayMath.NormalizePreferredPoolStored(Unesc(p[11]))
                                    : string.Empty;
                                cfg.DefaultPoolRedundancyMode = p.Length >= 13
                                    ? (MsrStoragePoolRedundancyMode)Mathf.Clamp(ParseInt(p[12], 0), 0, 2)
                                    : MsrStoragePoolRedundancyMode.SingleHostOpenZfs;
                                cfg.DefaultPoolReplicaTarget = p.Length >= 14
                                    ? MsrVeClusterConfig.NormalizeReplicaTargetStored(Unesc(p[13]))
                                    : string.Empty;
                                cfg.DefaultPoolSnapshotRpoSeconds = p.Length >= 15
                                    ? MsrVeClusterConfig.NormalizeSnapshotRpoSeconds(ParseInt(p[14], 60))
                                    : 60;
                                cfg.DefaultPoolAutoFailover = p.Length >= 16 && ParseInt(p[15]) != 0;
                            }
                        }
                        break;

                    case "SPOOL":
                        sawAnyStorageArrayMeta = true;
                        if (p.Length >= 4 && MsrHypervisorContext.TryParseScopedGroupKey(Unesc(p[1]), out long spScope, out string spCluster))
                        {
                            MsrVeClusterConfig cfg = MsrHypervisorContext.GetOrCreateClusterConfig(spScope, spCluster, allowAutoDrsDefault: false);
                            if (cfg != null)
                            {
                                string poolName = MsrStorageArrayMath.SanitizePoolName(Unesc(p[2]));
                                MsrRaidMode vdevMode = p.Length >= 5
                                    ? (MsrRaidMode)Mathf.Clamp(ParseInt(p[4], (int)cfg.DefaultPoolVdevMode), 0, 3)
                                    : cfg.DefaultPoolVdevMode;
                                MsrStoragePoolConfig spCfg = cfg.UpsertStoragePool(poolName, MsrPlacementPolicy.Balanced, vdevMode);
                                if (spCfg != null)
                                {
                                    spCfg.RedundancyMode = p.Length >= 6
                                        ? (MsrStoragePoolRedundancyMode)Mathf.Clamp(ParseInt(p[5], 0), 0, 2)
                                        : MsrStoragePoolRedundancyMode.SingleHostOpenZfs;
                                    spCfg.ReplicaTargetPoolName = p.Length >= 7
                                        ? MsrVeClusterConfig.NormalizeReplicaTargetStored(Unesc(p[6]))
                                        : string.Empty;
                                    spCfg.SnapshotRpoSeconds = p.Length >= 8
                                        ? MsrVeClusterConfig.NormalizeSnapshotRpoSeconds(ParseInt(p[7], 60))
                                        : 60;
                                    spCfg.AutoFailoverEnabled = p.Length >= 9 && ParseInt(p[8]) != 0;
                                }
                            }
                        }
                        break;

                    case "ZREP":
                        if (p.Length >= 12 && MsrHypervisorContext.TryParseScopedGroupKey(Unesc(p[1]), out long zrScope, out string zrGroup))
                        {
                            string pPool = MsrStorageArrayMath.SanitizePoolName(Unesc(p[2]));
                            string rPool = MsrStorageArrayMath.SanitizePoolName(Unesc(p[3]));
                            MsrZpoolReplicationState st = MsrHypervisorContext.GetOrCreateReplicationState(zrScope, zrGroup, pPool, rPool);
                            if (st != null)
                            {
                                st.HasValidSnapshot = ParseInt(p[4]) != 0;
                                st.SeedDoneGb = Math.Max(0f, ParseFloat(p[5]));
                                st.SeedTotalGb = Math.Max(0f, ParseFloat(p[6]));
                                st.DirtyDeltaGb = Math.Max(0f, ParseFloat(p[7]));
                                st.SecondsSinceLastSnapshot = Math.Max(0f, ParseFloat(p[8]));
                                st.PrimaryOfflineSeconds = Math.Max(0f, ParseFloat(p[9]));
                                st.LastReplRateGBps = Math.Max(0f, ParseFloat(p[10]));
                                st.IsPausedStale = ParseInt(p[11]) != 0;
                                st.ReservedReplicaTb = p.Length >= 13 ? Math.Max(0f, ParseFloat(p[12])) : 0f;
                            }
                        }
                        break;

                    case "SITE":
                        if (p.Length >= 4)
                        {
                            long siteScope = ParseLong(p[1]);
                            MsrSiteNetworkConfig siteCfg = MsrHypervisorContext.GetOrCreateSiteNetworkConfig(siteScope);
                            if (siteCfg != null)
                            {
                                int siteNum = ParseInt(p[2], 0);
                                if (siteNum > 0)
                                {
                                    siteCfg.SiteNumber = siteNum;
                                    if (siteNum >= MsrHypervisorContext.NextSiteNumber)
                                        MsrHypervisorContext.NextSiteNumber = siteNum + 1;
                                }
                                siteCfg.CustomSiteName = MsrSiteNetworkConfig.SanitizeSiteName(Unesc(p[3]));
                            }
                        }
                        break;

                    case "RORD":
                        if (p.Length >= 3)
                        {
                            long rordScope = ParseLong(p[1]);
                            MsrSiteNetworkConfig siteCfg = MsrHypervisorContext.GetOrCreateSiteNetworkConfig(rordScope);
                            if (siteCfg != null)
                            {
                                string rawIds = p[2];
                                var parsedIds = new List<long>();
                                if (!string.IsNullOrWhiteSpace(rawIds))
                                {
                                    string[] tokens = rawIds.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                                    for (int ti = 0; ti < tokens.Length; ti++)
                                    {
                                        long rid = ParseLong(tokens[ti]);
                                        if (rid != 0L) parsedIds.Add(rid);
                                    }
                                }
                                siteCfg.SetRackOrder(parsedIds);
                            }
                        }
                        break;

                    case "SATG":
                        if (p.Length >= 3)
                        {
                            long satScope = ParseLong(p[1]);
                            MsrSiteNetworkConfig siteCfg = MsrHypervisorContext.GetOrCreateSiteNetworkConfig(satScope);
                            if (siteCfg != null && !string.IsNullOrWhiteSpace(p[2]))
                            {
                                string[] tokens = p[2].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                                for (int ti = 0; ti < tokens.Length; ti++)
                                {
                                    long did = ParseLong(tokens[ti]);
                                    if (did != 0L) siteCfg.SetSatelliteDishIgnored(did, true);
                                }
                            }
                        }
                        break;

                    case "SATL":
                        if (p.Length >= 3)
                        {
                            long satScope = ParseLong(p[1]);
                            MsrSiteNetworkConfig siteCfg = MsrHypervisorContext.GetOrCreateSiteNetworkConfig(satScope);
                            if (siteCfg != null)
                            {
                                double exp = ParseDouble(p[2], 0.0);
                                if (exp > siteCfg.AlmanacExpiresAtCalendarSec)
                                    siteCfg.AlmanacExpiresAtCalendarSec = exp;
                            }
                        }
                        break;

                    case "APIN":
                        if (p.Length >= 4)
                        {
                            long pinScope = ParseLong(p[1]);
                            long srvId = ParseLong(p[2]);
                            long swId = ParseLong(p[3]);
                            MsrSiteNetworkConfig siteCfg = MsrHypervisorContext.GetOrCreateSiteNetworkConfig(pinScope);
                            if (siteCfg != null && srvId != 0L && swId != 0L)
                                siteCfg.SetServerAccessPin(srvId, swId);
                        }
                        break;

                    case "ADHA":
                        if (p.Length >= 3)
                        {
                            long dhScope = ParseLong(p[1]);
                            MsrSiteNetworkConfig siteCfg = MsrHypervisorContext.GetOrCreateSiteNetworkConfig(dhScope);
                            if (siteCfg != null && !string.IsNullOrWhiteSpace(p[2]))
                            {
                                string[] tokens = p[2].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                                for (int ti = 0; ti < tokens.Length; ti++)
                                {
                                    long sid = ParseLong(tokens[ti]);
                                    if (sid != 0L) siteCfg.SetServerDualHomed(sid, true);
                                }
                            }
                        }
                        break;

                    case "SVLAN":
                        if (p.Length >= 7)
                        {
                            long vlanScope = ParseLong(p[1]);
                            MsrSiteNetworkConfig siteCfg = MsrHypervisorContext.GetOrCreateSiteNetworkConfig(vlanScope);
                            if (siteCfg != null)
                            {
                                int vlanId = MsrVlanConfig.ClampVlanId(ParseInt(p[2], 1));
                                string vlanName = Unesc(p[3]);
                                var route = (MsrVlanRoutingMode)Mathf.Clamp(ParseInt(p[4]), 0, 3);
                                var tenancy = (MsrVlanTenancyMode)Mathf.Clamp(ParseInt(p[5]), 0, 1);
                                int qos = MsrVlanConfig.ClampWanQosPct(ParseInt(p[6], 100));
                                siteCfg.UpsertVlan(vlanId, vlanName, route, tenancy, qos);
                            }
                        }
                        break;

                    case "VLAN":
                        // Legacy per-cluster VLAN format -> seamlessly migrate into site-wide SiteNetworkConfigs
                        if (p.Length >= 7 && MsrHypervisorContext.TryParseScopedGroupKey(Unesc(p[1]), out long legacyVlanScope, out _))
                        {
                            MsrSiteNetworkConfig siteCfg = MsrHypervisorContext.GetOrCreateSiteNetworkConfig(legacyVlanScope);
                            if (siteCfg != null)
                            {
                                int vlanId = MsrVlanConfig.ClampVlanId(ParseInt(p[2], 1));
                                string vlanName = Unesc(p[3]);
                                var route = (MsrVlanRoutingMode)Mathf.Clamp(ParseInt(p[4]), 0, 3);
                                var tenancy = (MsrVlanTenancyMode)Mathf.Clamp(ParseInt(p[5]), 0, 1);
                                int qos = MsrVlanConfig.ClampWanQosPct(ParseInt(p[6], 100));
                                if (vlanId == 1 || siteCfg.FindVlan(vlanId) == null)
                                    siteCfg.UpsertVlan(vlanId, vlanName, route, tenancy, qos);
                            }
                        }
                        break;

                    case "TUN":
                        if (p.Length >= 6)
                        {
                            long fwA = ParseLong(p[1]);
                            int epA = Math.Max(1, ParseInt(p[2], 1));
                            long fwB = ParseLong(p[3]);
                            int epB = Math.Max(1, ParseInt(p[4], 1));
                            int order = Math.Max(1, ParseInt(p[5], 1));
                            if (fwA != 0L && fwB != 0L && fwA != fwB)
                            {
                                MsrHypervisorContext.SiteTunnels.Add(new MsrSiteTunnelRecord
                                {
                                    FirewallARefId = fwA,
                                    EpochA = epA,
                                    FirewallBRefId = fwB,
                                    EpochB = epB,
                                    CreatedOrder = order
                                });
                                if (order >= MsrHypervisorContext.NextTunnelCreatedOrder)
                                    MsrHypervisorContext.NextTunnelCreatedOrder = order + 1;
                            }
                        }
                        break;

                    case "MAINT":
                        if (p.Length >= 5)
                        {
                            long hostId = ParseLong(p[1]);
                            if (hostId != 0L)
                            {
                                var state = (MsrHostMaintenanceState)Mathf.Clamp(ParseInt(p[2]), 0, 2);
                                if (state != MsrHostMaintenanceState.Active)
                                {
                                    MsrHypervisorContext.MaintenanceHosts[hostId] = new MsrHostMaintenanceRecord
                                    {
                                        HostRefId = hostId,
                                        State = state,
                                        DrainElapsedSec = Math.Max(0f, ParseFloat(p[3])),
                                        DrainDurationSec = Math.Max(0.5f, ParseFloat(p[4], MsrHostMaintenanceRecord.DefaultDrainDurationSec))
                                    };
                                }
                            }
                        }
                        break;

                    case "HAFF":
                        if (p.Length >= 3)
                        {
                            long affHostId = ParseLong(p[1]);
                            if (affHostId != 0L)
                            {
                                var affRole = (MsrHostAffinityRole)Mathf.Clamp(ParseInt(p[2]), 0, 3);
                                if (affRole != MsrHostAffinityRole.Any)
                                    MsrHypervisorContext.HostAffinityByRefId[affHostId] = affRole;
                            }
                        }
                        break;

                    case "ONBD":
                        MsrHypervisorContext.OnboardingDismissed = ParseInt(p[1]) != 0;
                        break;

                    case "RACT":
                    case "RNOD":
                    case "RGRP":
                        MsrResearchEngine.ImportSerializedLine(p, isPreV7Save);
                        break;

                    case "CTEL":
                        if (allowTelemetry && p.Length >= 7 && contractById != null &&
                            contractById.TryGetValue(ParseInt(p[1]), out MsrActiveContract cTel))
                        {
                            MsrTelemetryWireCodec.TryApplyContractTelemetryLine(p, cTel);
                        }
                        break;

                    case "VTEL":
                        if (allowTelemetry && p.Length >= 10 && contractById != null &&
                            contractById.TryGetValue(ParseInt(p[1]), out MsrActiveContract vc))
                        {
                            MsrTelemetryWireCodec.TryApplyVmTelemetryLine(p, vc);
                        }
                        break;

                    case "UTEL":
                        if (allowTelemetry && p.Length >= 6)
                        {
                            long uid = ParseLong(p[1]);
                            if (uid != 0L)
                            {
                                MsrHypervisorContext.UnitLoadByRefId[uid] = ParseFloat(p[2]);
                                MsrHypervisorContext.UnitLedFlagsByRefId[uid] = (byte)Mathf.Clamp(ParseInt(p[3]), 0, 255);
                                MsrHypervisorContext.HostLiveCpuMhzByRefId[uid] = ParseFloat(p[4]);
                                MsrHypervisorContext.HostAllocatedVcpuByRefId[uid] = ParseInt(p[5]);
                                if (p.Length >= 10)
                                {
                                    MsrHypervisorContext.HostCpuDelayMsByRefId[uid] = Math.Max(0f, ParseFloat(p[6]));
                                    MsrHypervisorContext.HostGpuDelayMsByRefId[uid] = Math.Max(0f, ParseFloat(p[7]));
                                    MsrHypervisorContext.HostLiveGpuMhzByRefId[uid] = Math.Max(0f, ParseFloat(p[8]));
                                    MsrHypervisorContext.HostAllocatedVgpuByRefId[uid] = Math.Max(0, ParseInt(p[9]));
                                }
                                if (p.Length >= 11)
                                    MsrHypervisorContext.HostedLiveCustVmsByRefId[uid] = Math.Max(0, ParseInt(p[10]));
                                if (p.Length >= 12)
                                {
                                    var mState = (MsrHostMaintenanceState)Mathf.Clamp(ParseInt(p[11]), 0, 2);
                                    if (mState != MsrHostMaintenanceState.Active && !MsrHypervisorContext.MaintenanceHosts.ContainsKey(uid))
                                    {
                                        MsrHypervisorContext.MaintenanceHosts[uid] = new MsrHostMaintenanceRecord
                                        {
                                            HostRefId = uid,
                                            State = mState
                                        };
                                    }
                                }
                            }
                        }
                        break;

                    case "GSAN":
                        if (allowTelemetry && p.Length >= 3)
                        {
                            string skey = Unesc(p[1]);
                            if (!string.IsNullOrEmpty(skey))
                                MsrHypervisorContext.GroupSanIoDelayMsByKey[skey] = Math.Max(0f, ParseFloat(p[2]));
                        }
                        break;

                    case "RDVM":
                        if (allowTelemetry && p.Length >= 23)
                        {
                            var rdVm = new MsrVmInstance
                            {
                                VmId = ParseInt(p[1]),
                                Name = Unesc(p[2]),
                                CpuCores = ParseInt(p[3]),
                                RamGb = ParseInt(p[4]),
                                GpuCores = ParseInt(p[5]),
                                GpuVramGb = ParseInt(p[6]),
                                Status = (MsrVmStatus)Mathf.Clamp(ParseInt(p[7]), 0, 6),
                                HostComputeRefId = ParseLong(p[8]),
                                HostComputeName = Unesc(p[9]),
                                HostRackName = Unesc(p[10]),
                                LifecycleProgress = ParseFloat(p[17]),
                                LifecycleDurationSec = ParseFloat(p[18], 3.0f),
                                DemandCpuMhz = ParseFloat(p[19]),
                                LiveCpuMhz = ParseFloat(p[20]),
                                LiveCpuDuty = ParseFloat(p[21]),
                                StatusNote = Unesc(p[22]),
                                LiveRamGb = p.Length >= 25 ? ParseFloat(p[23]) : 0f,
                                LiveGpuMhz = p.Length >= 25 ? ParseFloat(p[24]) : 0f,
                                LiveStorageIoGbps = p.Length >= 28 ? ParseFloat(p[25]) : 0f,
                                LiveWanGbps = p.Length >= 28 ? ParseFloat(p[26]) : 0f,
                                LiveLanGbps = p.Length >= 28 ? ParseFloat(p[27]) : 0f,
                                EffectiveDelayMs = p.Length >= 36 ? Math.Max(0f, ParseFloat(p[32])) : 0f,
                                IsCpuClockCapped = p.Length >= 36 && ParseInt(p[33]) != 0,
                                IsGpuClockCapped = p.Length >= 36 && ParseInt(p[34]) != 0,
                                DemandGpuMhz = p.Length >= 36 ? Math.Max(0f, ParseFloat(p[35])) : 0f
                            };
                            if (rdVm.GpuCores > 0 && rdVm.LiveGpuMhz > 1f)
                                rdVm.LiveGpuDuty = Mathf.Clamp01(rdVm.LiveGpuMhz / (rdVm.GpuCores * 1500f));
                            var rdEntry = new MsrHypervisorEngine.MsrRdVmEntry
                            {
                                Vm = rdVm,
                                HostRackRefId = ParseLong(p[11]),
                                ScopeId = ParseLong(p[12]),
                                GroupName = Unesc(p[13]),
                                ProjectTitle = Unesc(p[14]),
                                NodeId = (MsrResearchNodeId)Mathf.Clamp(ParseInt(p[15]), -1, MsrResearchEngine.Nodes.Length - 1),
                                IsTransferWorker = ParseInt(p[16]) != 0,
                                SlotKey = p.Length >= 36 ? Unesc(p[28]) : string.Empty,
                                RoleKind = p.Length >= 36 ? (MsrResearchRoleKind)Mathf.Clamp(ParseInt(p[29]), 0, 9) : MsrResearchRoleKind.Control,
                                IsCoreFleet = p.Length >= 36 && ParseInt(p[30]) != 0,
                                IsSweepWorker = p.Length >= 36 && ParseInt(p[31]) != 0,
                                EffectiveDelayMs = rdVm.EffectiveDelayMs,
                                IsClockBottlenecked = rdVm.IsCpuClockCapped || rdVm.IsGpuClockCapped
                            };
                            MsrHypervisorContext.RegisterRdVm(rdEntry);
                        }
                        break;

                    case "MIGR":
                        if (allowTelemetry)
                            MsrHypervisorContext.LegacyRdMigrationNotice = Unesc(p[1]);
                        break;

                    case "RWLD":
                    case "RNTEL":
                    case "RQVM":
                    case "RGTEL":
                        if (allowTelemetry)
                            MsrResearchEngine.ImportNetworkTelemetryLine(p);
                        break;

                    case "TRUN":
                    case "TRPD":
                    case "TRDL":
                    case "TRLN":
                    case "TRHS":
                        MsrTradingEngine.ImportSerializedLine(p);
                        break;

                    case "TBRD":
                        if (p.Length >= 2)
                            MsrHypervisorContext.NextTenderArrivalSec = Math.Max(0f, ParseFloat(p[1], 180f));
                        break;

                    case "STORY":
                        if (p.Length >= 2)
                            MsrStoryArcService.ImportSerializedLine(Unesc(p[1]));
                        break;

                    case "SARR":
                        sawAnyStorageArrayMeta = true;
                        if (p.Length >= 14)
                        {
                            long sRefId = ParseLong(p[1]);
                            if (sRefId != 0L)
                            {
                                MsrStorageArrayState arr = MsrHypervisorContext.GetOrCreateStorageArray(sRefId);
                                arr.Mode = (MsrRaidMode)Mathf.Clamp(ParseInt(p[2]), 0, 3);
                                arr.SpareBayIndex = (sbyte)Mathf.Clamp(ParseInt(p[3], -1), -1, 7);
                                arr.MemberCount = (byte)Mathf.Clamp(ParseInt(p[4]), 0, 8);
                                string[] lbParts = p[5].Split(',');
                                string[] ltParts = p[6].Split(',');
                                for (int bi = 0; bi < 8; bi++)
                                {
                                    arr.LogicalMemberBays[bi] = bi < lbParts.Length ? (sbyte)Mathf.Clamp(ParseInt(lbParts[bi], -1), -1, 7) : (sbyte)-1;
                                    arr.LastKnownMemberTiers[bi] = bi < ltParts.Length ? (byte)Mathf.Clamp(ParseInt(ltParts[bi]), 0, 4) : (byte)0;
                                }
                                arr.EvictedFailedBayMask = (byte)Mathf.Clamp(ParseInt(p[7]), 0, 255);
                                arr.RebuildingBayIndex = (sbyte)Mathf.Clamp(ParseInt(p[8], -1), -3, 7);
                                arr.RebuildingDriveRefId = ParseLong(p[9]);
                                arr.RebuildDoneGb = Math.Max(0f, ParseFloat(p[10]));
                                arr.RebuildTotalGb = Math.Max(0f, ParseFloat(p[11]));
                                arr.IsProactiveRebuild = ParseInt(p[12]) != 0;
                                arr.AutoAssignReplacementAsSpare = ParseInt(p[13], 0) != 0;
                                arr.PoolName = p.Length >= 15 ? MsrStorageArrayMath.SanitizePoolName(Unesc(p[14])) : string.Empty;
                            arr.HasPendingPoolMove = p.Length >= 16 && ParseInt(p[15], 0) != 0;
                            arr.PendingPoolMoveTarget = p.Length >= 17 ? MsrStorageArrayMath.SanitizePoolName(Unesc(p[16])) : string.Empty;
                            }
                        }
                        break;

                    case "SVOL":
                        if (p.Length >= 11 && curContract != null && ParseInt(p[1]) == curContract.ContractId)
                        {
                            var ext = new MsrVolumeExtent
                            {
                                StorageRefId = ParseLong(p[3]),
                                BayMask = (byte)Mathf.Clamp(ParseInt(p[4], 255), 0, 255),
                                ShareWeight = Math.Max(0.01f, ParseFloat(p[5], 1f)),
                                MovingToStorageRefId = ParseLong(p[6]),
                                MovingToBayMask = (byte)Mathf.Clamp(ParseInt(p[7]), 0, 255),
                                MoveDoneGb = Math.Max(0f, ParseFloat(p[8])),
                                MoveTotalGb = Math.Max(0f, ParseFloat(p[9])),
                                NeedsResync = ParseInt(p[10]) != 0,
                                LastMoveRateGBps = p.Length >= 12 ? Math.Max(0f, ParseFloat(p[11])) : 0f,
                                IsBackgroundDrsMove = p.Length >= 13 && ParseInt(p[12]) != 0,
                                Replica1StorageRefId = p.Length >= 14 ? ParseLong(p[13]) : 0L,
                                Replica2StorageRefId = p.Length >= 15 ? ParseLong(p[14]) : 0L,
                                Replica1BayMask = p.Length >= 16 ? (byte)Mathf.Clamp(ParseInt(p[15], 255), 0, 255) : (byte)0xFF,
                                Replica2BayMask = p.Length >= 17 ? (byte)Mathf.Clamp(ParseInt(p[16], 255), 0, 255) : (byte)0xFF,
                                ReplicaFlags = p.Length >= 18 ? (byte)Mathf.Clamp(ParseInt(p[17]), 0, 255) : (byte)0,
                                PrimaryDirtyGb = p.Length >= 19 ? Math.Max(0f, ParseFloat(p[18])) : 0f,
                                Replica1DirtyGb = p.Length >= 20 ? Math.Max(0f, ParseFloat(p[19])) : 0f,
                                Replica2DirtyGb = p.Length >= 21 ? Math.Max(0f, ParseFloat(p[20])) : 0f,
                                OutageGraceSec = p.Length >= 22 ? Math.Max(0f, ParseFloat(p[21])) : 0f
                            };
                            if (ParseInt(p[2]) != 0)
                                curContract.MigrationDestExtents.Add(ext);
                            else
                                curContract.VolumeExtents.Add(ext);
                        }
                        break;

                    case "RVOL":
                        if (p.Length >= 9)
                        {
                            string rKey = Unesc(p[1]);
                            if (!string.IsNullOrEmpty(rKey))
                            {
                                if (!MsrHypervisorContext.RdVolumeExtentsByGroup.TryGetValue(rKey, out var rlist))
                                {
                                    rlist = new List<MsrVolumeExtent>(2);
                                    MsrHypervisorContext.RdVolumeExtentsByGroup[rKey] = rlist;
                                }
                                rlist.Add(new MsrVolumeExtent
                                {
                                    StorageRefId = ParseLong(p[2]),
                                    BayMask = (byte)Mathf.Clamp(ParseInt(p[3], 255), 0, 255),
                                    ShareWeight = Math.Max(0.01f, ParseFloat(p[4], 1f)),
                                    MovingToStorageRefId = ParseLong(p[5]),
                                    MovingToBayMask = (byte)Mathf.Clamp(ParseInt(p[6]), 0, 255),
                                    MoveDoneGb = Math.Max(0f, ParseFloat(p[7])),
                                    MoveTotalGb = Math.Max(0f, ParseFloat(p[8])),
                                    LastMoveRateGBps = p.Length >= 10 ? Math.Max(0f, ParseFloat(p[9])) : 0f,
                                    IsBackgroundDrsMove = p.Length >= 11 && ParseInt(p[10]) != 0,
                                    Replica1StorageRefId = p.Length >= 12 ? ParseLong(p[11]) : 0L,
                                    Replica2StorageRefId = p.Length >= 13 ? ParseLong(p[12]) : 0L,
                                    Replica1BayMask = p.Length >= 14 ? (byte)Mathf.Clamp(ParseInt(p[13], 255), 0, 255) : (byte)0xFF,
                                    Replica2BayMask = p.Length >= 15 ? (byte)Mathf.Clamp(ParseInt(p[14], 255), 0, 255) : (byte)0xFF,
                                    ReplicaFlags = p.Length >= 16 ? (byte)Mathf.Clamp(ParseInt(p[15]), 0, 255) : (byte)0,
                                    PrimaryDirtyGb = p.Length >= 17 ? Math.Max(0f, ParseFloat(p[16])) : 0f,
                                    Replica1DirtyGb = p.Length >= 18 ? Math.Max(0f, ParseFloat(p[17])) : 0f,
                                    Replica2DirtyGb = p.Length >= 19 ? Math.Max(0f, ParseFloat(p[18])) : 0f,
                                    OutageGraceSec = p.Length >= 20 ? Math.Max(0f, ParseFloat(p[19])) : 0f
                                });
                            }
                        }
                        break;

                    case "ATEL":
                        if (allowTelemetry && p.Length >= 12)
                        {
                            long sRefId = ParseLong(p[1]);
                            if (sRefId != 0L)
                            {
                                MsrStorageArrayState arr = MsrHypervisorContext.GetOrCreateStorageArray(sRefId);
                                MsrTelemetryWireCodec.TryApplyArrayTelemetryLine(p, arr);
                            }
                        }
                        break;

                    case "FTEL":
                        if (allowTelemetry && p.Length >= 20)
                        {
                            long fScope = ParseLong(p[1]);
                            var ft = MsrHypervisorContext.GetOrCreateSyncedFabricTelemetry(fScope);
                            if (ft != null)
                            {
                                ft.CrossSwitchLanGbps = Math.Max(0f, ParseFloat(p[2]));
                                ft.NorthSouthSharedWanGbps = Math.Max(0f, ParseFloat(p[3]));
                                ft.NorthSouthSharedEncryptedGbps = Math.Max(0f, ParseFloat(p[4]));
                                ft.TransferSharedWanGbps = Math.Max(0f, ParseFloat(p[5]));
                                ft.TransferSharedEncryptedGbps = Math.Max(0f, ParseFloat(p[6]));
                                ft.TotalSiteWanTrafficGbps = Math.Max(0f, ParseFloat(p[7]));
                                var tw = new MsrTieredWanResult
                                {
                                    CardGbpsT1 = Math.Max(0f, ParseFloat(p[8])),
                                    CardGbpsT2 = Math.Max(0f, ParseFloat(p[9])),
                                    CardGbpsT3 = Math.Max(0f, ParseFloat(p[10])),
                                    CardGbpsT4 = Math.Max(0f, ParseFloat(p[11])),
                                    DishGbpsT1 = Math.Max(0f, ParseFloat(p[12])),
                                    DishGbpsT2 = Math.Max(0f, ParseFloat(p[13])),
                                    DishGbpsT3 = Math.Max(0f, ParseFloat(p[14])),
                                    DishGbpsT4 = Math.Max(0f, ParseFloat(p[15])),
                                    EffectiveAtLeastT1 = Math.Max(0f, ParseFloat(p[16])),
                                    EffectiveAtLeastT2 = Math.Max(0f, ParseFloat(p[17])),
                                    EffectiveAtLeastT3 = Math.Max(0f, ParseFloat(p[18])),
                                    EffectiveAtLeastT4 = Math.Max(0f, ParseFloat(p[19]))
                                };
                                tw.BestEffectiveTier = tw.EffectiveAtLeastT4 > 0.01f ? 4
                                    : tw.EffectiveAtLeastT3 > 0.01f ? 3
                                    : tw.EffectiveAtLeastT2 > 0.01f ? 2
                                    : tw.EffectiveAtLeastT1 > 0.01f ? 1 : 0;
                                ft.TieredWan = tw;
                            }
                        }
                        break;

                    case "FUTL":
                        if (allowTelemetry && p.Length >= 4)
                        {
                            long fScope = ParseLong(p[1]);
                            long swId = ParseLong(p[2]);
                            float uGbps = Math.Max(0f, ParseFloat(p[3]));
                            var ft = MsrHypervisorContext.GetOrCreateSyncedFabricTelemetry(fScope);
                            if (ft != null && swId != 0L)
                                ft.AccessUplinkTrafficBySwitchId[swId] = uGbps;
                        }
                        break;

                    case "FDTL":
                        if (allowTelemetry && p.Length >= 5)
                        {
                            long fScope = ParseLong(p[1]);
                            long fwId = ParseLong(p[2]);
                            float rawW = Math.Max(0f, ParseFloat(p[3]));
                            float encW = Math.Max(0f, ParseFloat(p[4]));
                            var ft = MsrHypervisorContext.GetOrCreateSyncedFabricTelemetry(fScope);
                            if (ft != null && fwId != 0L)
                            {
                                ft.DedicatedFwWanByRefId[fwId] = rawW;
                                ft.DedicatedFwEncByRefId[fwId] = encW;
                            }
                        }
                        break;
                }
            }

            if (!sawMktLine)
            {
                MsrGlobalMarketEngine.Reset();
            }
            else if (!sawMkthLine)
            {
                if (allowTelemetry) MsrGlobalMarketEngine.SyncClientHistoryToClock();
                else MsrGlobalMarketEngine.BackfillHistoryFromCurrentClock();
                MsrGlobalMarketEngine.RecomputeLiveRates();
            }
            else
            {
                MsrGlobalMarketEngine.RecomputeLiveRates();
            }

            // Ensure legacy V1/V2 saves initialize persisted LiveStorageTb / LiveExtraStorageTb consistently
            for (int i = 0; i < MsrHypervisorContext.ActiveContracts.Count; i++)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[i];
                if (c.Phase == MsrContractPhase.Downloading) continue;
                float fill = c.Mode == MsrWorkloadMode.BatchJob ? 0.70f : 0.55f;
                if (c.CurrentExtraStorageTb > 0.001f && c.LiveExtraStorageTb <= 0.0001f)
                    c.LiveExtraStorageTb = c.CurrentExtraStorageTb * fill;
                for (int v = 0; v < c.Vms.Count; v++)
                {
                    MsrVmInstance vm = c.Vms[v];
                    if (vm.StorageTb > 0.001f && !vm.IsDownloadingExpansion && vm.LiveStorageTb <= 0.0001f)
                        vm.LiveStorageTb = vm.StorageTb * fill;
                }
            }

            // V1/V2 -> V3 migration guard: defer 4:1 seeding until BuildNetworkBuckets runs
            // RebindBridgedNetworkPolicies so bridged/lowest-ReferenceId explicit GOVC caps are preserved.
            if (isPreV3Save && !allowTelemetry)
            {
                MsrHypervisorContext.PendingLegacyV2GroupOvercommitMigration = true;
            }

            if (isPreV5Save && !allowTelemetry)
            {
                MigrateLegacyPreV5ContractIsolation();
            }

            if (isPreV7Save && !allowTelemetry)
            {
                MigrateLegacyPreV7ResearchGroups();
            }

            // Pre-ZFS v0.9.0 save compatibility: preserve Stripe (100% raw capacity) on clusters with active contracts that had no CLST|/SARR|/SPOOL| metadata
            if (!allowTelemetry && !sawAnyStorageArrayMeta && MsrHypervisorContext.ActiveContracts.Count > 0)
            {
                for (int i = 0; i < MsrHypervisorContext.ActiveContracts.Count; i++)
                {
                    MsrActiveContract c = MsrHypervisorContext.ActiveContracts[i];
                    if (c == null || string.IsNullOrEmpty(c.GroupName)) continue;
                    if (MsrHypervisorContext.FindClusterConfig(c.AnchorRackRefId, c.GroupName) == null)
                    {
                        MsrVeClusterConfig legCfg = MsrHypervisorContext.GetOrCreateClusterConfig(c.AnchorRackRefId, c.GroupName, allowAutoDrsDefault: false);
                        if (legCfg != null)
                            legCfg.DefaultPoolVdevMode = MsrRaidMode.Jbod;
                    }
                }
            }

            // One-time seamless migration for legacy V1 saves (SLA switched from Cr/min -> Cr/hr at 90x lower, Batch / 15)
            if (legacyV1Payouts && !allowTelemetry)
            {
                for (int i = 0; i < MsrHypervisorContext.AvailableOffers.Count; i++)
                {
                    MsrContractOffer o = MsrHypervisorContext.AvailableOffers[i];
                    o.PayoutPerCycle = o.Mode == MsrWorkloadMode.SlaContinuous
                        ? Math.Max(10, Mathf.RoundToInt(o.PayoutPerCycle * (2f / 3f)))
                        : Math.Max(5, Mathf.RoundToInt(o.PayoutPerCycle / 15f));
                }
                for (int i = 0; i < MsrHypervisorContext.ActiveContracts.Count; i++)
                {
                    MsrActiveContract c = MsrHypervisorContext.ActiveContracts[i];
                    if (c.Mode == MsrWorkloadMode.SlaContinuous)
                    {
                        c.BasePayoutPerCycle = Math.Max(10, Mathf.RoundToInt(c.BasePayoutPerCycle * (2f / 3f)));
                        c.CurrentPayoutPerCycle = Math.Max(10, Mathf.RoundToInt(c.CurrentPayoutPerCycle * (2f / 3f)));
                        if (c.PendingOrder != null)
                            c.PendingOrder.DeltaPayoutPerCycle = Mathf.RoundToInt(c.PendingOrder.DeltaPayoutPerCycle * (2f / 3f));
                    }
                    else
                    {
                        c.BasePayoutPerCycle = Math.Max(5, Mathf.RoundToInt(c.BasePayoutPerCycle / 15f));
                        c.CurrentPayoutPerCycle = Math.Max(5, Mathf.RoundToInt(c.CurrentPayoutPerCycle / 15f));
                    }
                }
            }
        }

        private static void MigrateLegacyPreV5ContractIsolation()
        {
            for (int i = 0; i < MsrHypervisorContext.ActiveContracts.Count; i++)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[i];
                if (!c.IsDedicatedGroup && !c.RequiresBlackBoxL2)
                    continue;
                MsrSiteNetworkConfig siteCfg = MsrHypervisorContext.GetOrCreateSiteNetworkConfig(c.AnchorRackRefId);
                if (siteCfg == null) continue;
                if (siteCfg.Vlans.Count >= MsrSiteNetworkConfig.MaxVlansPerSite)
                {
                    c.VlanId = 1;
                    continue;
                }
                int vid = siteCfg.SuggestNextVlanId();
                MsrVlanRoutingMode route = c.RequiresBlackBoxL2
                    ? MsrVlanRoutingMode.AirGapEnclave
                    : (c.RequiresPinFirewall ? MsrVlanRoutingMode.FirewallPin : MsrVlanRoutingMode.PublicWan);
                siteCfg.UpsertVlan(vid, c.ClientName, route, MsrVlanTenancyMode.SingleClientIsolated, 100);
                c.VlanId = vid;
            }
        }

        private static void UpgradeLegacyVmNames()
        {
            var usedPrefixes = MsrHypervisorContext.CollectActiveDeploymentPrefixes();
            for (int i = 0; i < MsrHypervisorContext.ActiveContracts.Count; i++)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[i];
                if (!MsrContractGenerator.IsLegacyGenericPrefix(c.VmPrefix)) continue;

                string newPrefix = MsrContractGenerator.BuildDeploymentPrefix(c.ClientName, c.Title, c.ContractId, usedPrefixes);
                usedPrefixes.Add(newPrefix);
                c.VmPrefix = newPrefix;

                // Clear old names first so per-role numbering starts cleanly from -01
                for (int v = 0; v < c.Vms.Count; v++)
                    c.Vms[v].Name = string.Empty;
                for (int v = 0; v < c.Vms.Count; v++)
                    c.Vms[v].Name = MsrContractGenerator.NextTopologyVmName(c, forcedSlotIndex: v);

                c.NextVmSequence = Math.Max(c.NextVmSequence, c.Vms.Count + 1);
            }
        }

        private static void MigrateLegacyPreV7ResearchGroups()
        {
            if (MsrResearchEngine.RdEnabledGroups.Count == 0) return;

            List<string> skippedContractsClusters = null;
            foreach (string rawKey in MsrResearchEngine.RdEnabledGroups)
            {
                if (!MsrHypervisorContext.TryParseScopedGroupKey(rawKey, out long scopeId, out string grp))
                    continue;

                MsrVeClusterConfig cfg = MsrHypervisorContext.GetOrCreateClusterConfig(scopeId, grp, allowAutoDrsDefault: false);
                if (cfg == null) continue;

                if (MsrHypervisorContext.CountContractsBlockingResearchRole(scopeId, grp) == 0)
                {
                    cfg.Role = MsrClusterRole.ResearchLab;
                    cfg.DefaultPoolVdevMode = MsrRaidMode.Jbod;
                }
                else
                {
                    cfg.Role = MsrClusterRole.Production;
                    if (skippedContractsClusters == null) skippedContractsClusters = new List<string>();
                    skippedContractsClusters.Add(grp);
                }
            }

            if (skippedContractsClusters != null && skippedContractsClusters.Count > 0)
            {
                MsrHypervisorContext.LegacyRdMigrationNotice =
                    $"Legacy save migrated to Living R&D Labs: {string.Join(", ", skippedContractsClusters)} kept as Production due to active/migrating Contracts. Open Research -> R&D Lab Clusters to dedicate an idle cluster.";
            }

            MsrResearchEngine.RdEnabledGroups.Clear();
        }

        private static void HydrateClientArrayDerivedFields(
            MsrStorageServer storSrv,
            MsrStorageArrayState arr)
        {
            if (storSrv == null || arr == null) return;

            byte t0 = 0, t1 = 0, t2 = 0, t3 = 0, t4 = 0, t5 = 0, t6 = 0, t7 = 0;
            bool ok0 = false, ok1 = false, ok2 = false, ok3 = false, ok4 = false, ok5 = false, ok6 = false, ok7 = false;
            float rawOnlineTb = 0f;

            var slots = storSrv.Slots;
            int cnt = slots != null ? Math.Min(slots.Count, MsrStorageServer.DriveBayCount) : 0;
            for (int b = 0; b < 8; b++)
            {
                byte tier = 0;
                bool occupied = false;
                bool healthy = false;
                long drvRef = 0L;
                byte smart = 0;
                if (b < cnt && slots[b]?.Get() is MsrComponentItem comp && comp.Kind == MsrComponentKind.Drive)
                {
                    occupied = true;
                    tier = (byte)Mathf.Clamp(comp.Tier, 1, 4);
                    drvRef = comp.ReferenceId;
                    smart = (byte)comp.SmartHealthPct;
                    healthy = !comp.IsDriveFailed;
                    if (healthy && (arr.EvictedFailedBayMask & (1 << b)) == 0 && b != arr.SpareBayIndex)
                        rawOnlineTb += MsrStorageArrayMath.GetDriveCapacityTb(tier);
                }
                arr.LastBayOccupied[b] = occupied;
                arr.LastBayHealthy[b] = healthy;
                arr.LastBayTier[b] = tier;
                arr.LastBayDriveRefId[b] = drvRef;
                arr.LastBaySmartPct[b] = smart;
                switch (b)
                {
                    case 0: t0 = tier; ok0 = healthy; break;
                    case 1: t1 = tier; ok1 = healthy; break;
                    case 2: t2 = tier; ok2 = healthy; break;
                    case 3: t3 = tier; ok3 = healthy; break;
                    case 4: t4 = tier; ok4 = healthy; break;
                    case 5: t5 = tier; ok5 = healthy; break;
                    case 6: t6 = tier; ok6 = healthy; break;
                    case 7: t7 = tier; ok7 = healthy; break;
                }
            }

            MsrStorageUnitArrayMirror tempMirror = arr.BuildMirror();
            MsrStorageArrayMath.ComputeCapacityFromMirror(
                in tempMirror,
                t0, t1, t2, t3, t4, t5, t6, t7,
                ok0, ok1, ok2, ok3, ok4, ok5, ok6, ok7,
                out float usableTb,
                out float effIo,
                out MsrArrayHealth calcHealth,
                out byte actMembers,
                out byte faults);

            arr.RawOnlineTb = rawOnlineTb;
            arr.UsableTb = usableTb;
            arr.EffectiveIoGbps = effIo;
            arr.ActiveLogicalMembers = actMembers;
            arr.ActiveLogicalFaults = faults;
            if (!arr.HasTelemetryFromSync)
                arr.Health = calcHealth;
        }

        private static void HydrateClientArrayVolumeAllocations()
        {
            foreach (var kv in MsrHypervisorContext.StorageArraysByRefId)
            {
                MsrStorageArrayState arr = kv.Value;
                if (arr == null) continue;
                arr.HasMovingVolume = false;
                for (int b = 0; b < 8; b++)
                {
                    arr.JbodBayAllocatedTb[b] = 0f;
                    arr.JbodBayLiveUsedTb[b] = 0f;
                }
            }

            for (int ci = 0; ci < MsrHypervisorContext.ActiveContracts.Count; ci++)
            {
                MsrActiveContract c = MsrHypervisorContext.ActiveContracts[ci];
                if (c == null) continue;
                AccumulateHydratedExtents(c.VolumeExtents, c.TotalStorageTb, c.TotalLiveStorageTb);
                AccumulateHydratedExtents(c.MigrationDestExtents, c.TotalStorageTb, c.TotalLiveStorageTb * c.MigrationFraction);
            }

            foreach (var kv in MsrHypervisorContext.RdVolumeExtentsByGroup)
            {
                if (!MsrHypervisorContext.TryParseScopedGroupKey(kv.Key, out long scopeId, out string grpName))
                    continue;
                float rdTb = MsrResearchEngine.GetGroupRdStorageUsedTb(scopeId, grpName);
                AccumulateHydratedExtents(kv.Value, rdTb, rdTb);
            }
        }

        private static readonly List<IMsrComputeHost> _syncBladeScratch = new List<IMsrComputeHost>(8);

        private static void AccumulateHydratedExtents(List<MsrVolumeExtent> exts, float totalAllocTb, float totalLiveTb)
        {
            if (exts == null) return;
            for (int ei = 0; ei < exts.Count; ei++)
            {
                MsrVolumeExtent ext = exts[ei];
                float extAlloc = totalAllocTb * ext.ShareWeight;
                float extLive = totalLiveTb * ext.ShareWeight;
                if (MsrHypervisorContext.StorageArraysByRefId.TryGetValue(ext.StorageRefId, out MsrStorageArrayState arr) && arr != null)
                {
                    if (ext.IsMoving)
                        arr.HasMovingVolume = true;
                    if (!ext.NeedsResync && arr.Mode == MsrRaidMode.Jbod)
                        DistributeHydratedJbodUsage(arr, ext.BayMask, extAlloc, extLive);
                }
                if (!ext.NeedsResync && ext.Replica1StorageRefId != 0L &&
                    MsrHypervisorContext.StorageArraysByRefId.TryGetValue(ext.Replica1StorageRefId, out MsrStorageArrayState r1Arr) &&
                    r1Arr != null && r1Arr.Mode == MsrRaidMode.Jbod)
                {
                    DistributeHydratedJbodUsage(r1Arr, ext.Replica1BayMask, extAlloc, extLive);
                }
                if (!ext.NeedsResync && ext.Replica2StorageRefId != 0L &&
                    MsrHypervisorContext.StorageArraysByRefId.TryGetValue(ext.Replica2StorageRefId, out MsrStorageArrayState r2Arr) &&
                    r2Arr != null && r2Arr.Mode == MsrRaidMode.Jbod)
                {
                    DistributeHydratedJbodUsage(r2Arr, ext.Replica2BayMask, extAlloc, extLive);
                }
                if (ext.IsMoving && ext.MovingToStorageRefId != 0L &&
                    MsrHypervisorContext.StorageArraysByRefId.TryGetValue(ext.MovingToStorageRefId, out MsrStorageArrayState dstArr) && dstArr != null)
                {
                    dstArr.HasMovingVolume = true;
                    if (dstArr.Mode == MsrRaidMode.Jbod)
                    {
                        byte dstMask = ext.MovingToStorageRefId == ext.StorageRefId
                            ? (byte)(ext.MovingToBayMask & ~ext.BayMask)
                            : ext.MovingToBayMask;
                        if (dstMask != 0)
                        {
                            float frac = ext.MoveFraction;
                            DistributeHydratedJbodUsage(dstArr, dstMask, extAlloc, extLive * frac);
                        }
                    }
                }
            }
        }

        private static void DistributeHydratedJbodUsage(MsrStorageArrayState arr, byte bayMask, float allocTb, float liveTb)
        {
            float sumCap = 0f;
            for (int b = 0; b < 8; b++)
            {
                if ((bayMask & (1 << b)) == 0) continue;
                if (arr.LastBayTier[b] > 0 && arr.LastBaySmartPct[b] > 0 && (arr.EvictedFailedBayMask & (1 << b)) == 0)
                    sumCap += MsrStorageArrayMath.GetDriveCapacityTb(arr.LastBayTier[b]);
            }
            if (sumCap <= 0.01f) return;
            for (int b = 0; b < 8; b++)
            {
                if ((bayMask & (1 << b)) == 0) continue;
                if (arr.LastBayTier[b] > 0 && arr.LastBaySmartPct[b] > 0 && (arr.EvictedFailedBayMask & (1 << b)) == 0)
                {
                    float share = MsrStorageArrayMath.GetDriveCapacityTb(arr.LastBayTier[b]) / sumCap;
                    arr.JbodBayAllocatedTb[b] += allocTb * share;
                    arr.JbodBayLiveUsedTb[b] += liveTb * share;
                }
            }
        }

        public static string Esc(string s) => MsrTelemetryWireCodec.Esc(s);

        public static string Unesc(string s) => MsrTelemetryWireCodec.Unesc(s);

        private static int ParseInt(string s, int def = 0) =>
            int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : def;

        private static long ParseLong(string s, long def = 0L) =>
            long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : def;

        private static float ParseFloat(string s, float def = 0f) =>
            float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : def;

        private static double ParseDouble(string s, double def = 0.0) =>
            double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : def;
    }
}
