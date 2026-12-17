using System;
using System.Collections.Generic;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Step A (WAN downloads, batch uploads, and customer offboarding exports) and
    /// Step B (inter-group LAN + SAN Live Migrations) of the 0.5 s hypervisor tick pipeline.
    /// </summary>
    internal static class MsrTransferPipeline
    {
        private static readonly List<(MsrActiveContract contract, MsrVmInstance expVm)> _activeTransfersScratch =
            new List<(MsrActiveContract contract, MsrVmInstance expVm)>(16);
        private static readonly List<MsrActiveContract> _migratingScratch = new List<MsrActiveContract>(8);
        private static readonly List<(MsrActiveContract contract, MsrNetworkBucket srcBucket)> _crossSiteMigsScratch =
            new List<(MsrActiveContract contract, MsrNetworkBucket srcBucket)>(8);
        private static readonly Dictionary<MsrVlanGroupKey, float> _vlanLiveSlaWanScratch =
            new Dictionary<MsrVlanGroupKey, float>(32);
        private static readonly Dictionary<MsrVlanGroupKey, float> _vlanUsedBulkWanScratch =
            new Dictionary<MsrVlanGroupKey, float>(32);
        private static readonly Dictionary<MsrVlanGroupKey, int> _vlanTransferRemCountScratch =
            new Dictionary<MsrVlanGroupKey, int>(32);

        public static void TickNetworkWanTransfers(
            MsrNetworkBucket net, List<MsrActiveContract> contracts, float dt, List<MsrActiveContract> toRemove)
        {
            _activeTransfersScratch.Clear();
            _vlanLiveSlaWanScratch.Clear();
            _vlanUsedBulkWanScratch.Clear();
            _vlanTransferRemCountScratch.Clear();
            var activeTransfers = _activeTransfersScratch;
            float liveSlaWanGbps = 0f;

            for (int i = 0; i < contracts.Count; i++)
            {
                MsrActiveContract c = contracts[i];
                var vKey = new MsrVlanGroupKey(c.GroupName, c.VlanId);
                if (c.Phase == MsrContractPhase.Downloading || c.Phase == MsrContractPhase.Uploading)
                {
                    activeTransfers.Add((c, null));
                    _vlanTransferRemCountScratch[vKey] = (_vlanTransferRemCountScratch.TryGetValue(vKey, out int vc) ? vc : 0) + 1;
                }
                else if (c.Phase == MsrContractPhase.Terminating)
                {
                    if (c.IsInOffboardNotice)
                    {
                        // Stage 1: Mandatory Notice Period — client stays live on your WAN & hosts while preparing migration
                        liveSlaWanGbps += c.TotalWanGbps;
                        _vlanLiveSlaWanScratch[vKey] = (_vlanLiveSlaWanScratch.TryGetValue(vKey, out float vs1) ? vs1 : 0f) + c.TotalWanGbps;
                        c.OffboardNoticeRemainingSec = Math.Max(0f, c.OffboardNoticeRemainingSec - dt);
                        if (c.OffboardNoticeRemainingSec <= 0.01f)
                        {
                            c.OffboardNoticeRemainingSec = 0f;
                            c.TransferBottleneck = "Preparing WAN export...";
                            c.HealthNote = $"Notice complete — exporting {c.TransferTotalGb:F1} GB over WAN...";
                        }
                        continue;
                    }

                    // Stage 2: WAN Data Export — tick export timeout cleanly once (even if WAN/SAN are offline)
                    if (c.TransferDoneGb < c.TransferTotalGb - 0.001f)
                    {
                        c.BatchDeadlineRemainingSec -= dt;
                        if (c.BatchDeadlineRemainingSec <= 0f)
                        {
                            MsrContractBillingService.FailContract(c, "Offboarding export timed out (WAN/SAN offline)", toRemove);
                            continue;
                        }
                        activeTransfers.Add((c, null));
                        _vlanTransferRemCountScratch[vKey] = (_vlanTransferRemCountScratch.TryGetValue(vKey, out int vc2) ? vc2 : 0) + 1;
                    }
                }
                else if (c.Phase == MsrContractPhase.Running || c.Phase == MsrContractPhase.Migrating)
                {
                    liveSlaWanGbps += c.TotalWanGbps;
                    _vlanLiveSlaWanScratch[vKey] = (_vlanLiveSlaWanScratch.TryGetValue(vKey, out float vs2) ? vs2 : 0f) + c.TotalWanGbps;
                    for (int v = 0; v < c.Vms.Count; v++)
                    {
                        if (c.Vms[v].IsDownloadingExpansion)
                        {
                            activeTransfers.Add((c, c.Vms[v]));
                            _vlanTransferRemCountScratch[vKey] = (_vlanTransferRemCountScratch.TryGetValue(vKey, out int vc3) ? vc3 : 0) + 1;
                        }
                    }
                }
            }

            if (activeTransfers.Count == 0) return;

            float totalWanGBps = net.TotalWanBandwidthGbps / 8f;
            // Reserve at least 40% of WAN for active transfers so running SLA contracts don't deadlock downloads
            float freeWanGBps = Math.Max(totalWanGBps * 0.40f, (net.TotalWanBandwidthGbps - liveSlaWanGbps) / 8f);
            float perTransferWanGBps = totalWanGBps > 0.001f ? (freeWanGBps / activeTransfers.Count) : 0f;

            for (int i = 0; i < activeTransfers.Count; i++)
            {
                var (c, expVm) = activeTransfers[i];
                float groupSanGBps = net.StorageIoByGroup.TryGetValue(c.GroupName, out float san) ? san : 0f;

                if (totalWanGBps <= 0.001f)
                {
                    c.LastTransferRateGBps = 0f;
                    c.TransferBottleneck = "No online WAN Uplink";
                    if (expVm != null) expVm.StatusNote = "Waiting for WAN Uplink";
                    else c.HealthNote = "Paused — install/power WAN Uplink Module";
                    continue;
                }

                if (groupSanGBps <= 0.001f)
                {
                    c.LastTransferRateGBps = 0f;
                    c.TransferBottleneck = "Group SAN Offline";
                    if (expVm != null) expVm.StatusNote = "Waiting for Group Storage";
                    else c.HealthNote = $"Paused — no online Storage Server in '{c.GroupName}'";
                    continue;
                }

                if ((expVm != null || c.Phase == MsrContractPhase.Downloading) && net.SanFullGroups.Contains(c.GroupName))
                {
                    c.LastTransferRateGBps = 0f;
                    c.TransferBottleneck = "Group SAN FULL (100%)";
                    if (expVm != null) expVm.StatusNote = "Paused — Group SAN FULL (100%)";
                    else c.HealthNote = $"Paused — Group '{c.GroupName}' physical SAN is 100% FULL!";
                    continue;
                }

                MsrVeClusterConfig cfg = MsrHypervisorContext.FindClusterConfig(net.ScopeId, c.GroupName);
                MsrVlanConfig vlan = cfg != null ? cfg.GetVlan(c.VlanId) : null;
                if (vlan != null && vlan.RoutingMode == MsrVlanRoutingMode.InternalSanOnly)
                {
                    c.LastTransferRateGBps = 0f;
                    c.TransferBottleneck = $"VLAN {vlan.VlanId} Internal/SAN-Only";
                    if (expVm != null) expVm.StatusNote = c.TransferBottleneck;
                    else c.HealthNote = $"Paused — {c.TransferBottleneck} (no WAN route)";
                    continue;
                }

                var vKey = new MsrVlanGroupKey(c.GroupName, c.VlanId);
                float rateGBps = Math.Min(perTransferWanGBps, groupSanGBps);
                bool qosClamped = false;
                int qosPct = vlan != null ? vlan.WanQosCapPct : 100;
                if (qosPct < 100)
                {
                    float vlanCeilingGbps = net.TotalWanBandwidthGbps * (qosPct * 0.01f);
                    float vlanLiveSlaGbps = _vlanLiveSlaWanScratch.TryGetValue(vKey, out float ls) ? ls : 0f;
                    float vlanUsedBulkGBps = _vlanUsedBulkWanScratch.TryGetValue(vKey, out float ub) ? ub : 0f;
                    float vlanFreeBulkGBps = Math.Max(0f, (vlanCeilingGbps - vlanLiveSlaGbps) / 8f - vlanUsedBulkGBps);
                    int remCount = _vlanTransferRemCountScratch.TryGetValue(vKey, out int rc) && rc > 0 ? rc : 1;
                    float fairVlanCapGBps = vlanFreeBulkGBps / remCount;
                    if (fairVlanCapGBps < rateGBps)
                    {
                        rateGBps = fairVlanCapGBps;
                        qosClamped = true;
                    }
                    _vlanUsedBulkWanScratch[vKey] = vlanUsedBulkGBps + rateGBps;
                    _vlanTransferRemCountScratch[vKey] = Math.Max(0, remCount - 1);
                }

                string bottle = qosClamped
                    ? $"VLAN {vlan.VlanId} QoS ({qosPct}% cap · {rateGBps:F2} GB/s)"
                    : (perTransferWanGBps <= groupSanGBps
                        ? $"WAN ({rateGBps:F2} GB/s)"
                        : $"SAN I/O ({rateGBps:F2} GB/s)");

                net.ActiveWanTrafficGBps += rateGBps;
                net.ActiveLanTrafficGBps += rateGBps;
                net.StorageActiveIoByGroup[c.GroupName] = (net.StorageActiveIoByGroup.TryGetValue(c.GroupName, out float curIo) ? curIo : 0f) + rateGBps;

                if (expVm != null)
                {
                    expVm.DownloadDoneGb = Math.Min(expVm.DownloadTotalGb, expVm.DownloadDoneGb + rateGBps * dt);
                    expVm.StatusNote = $"Downloading {expVm.DownloadFraction * 100f:F0}% ({rateGBps:F2} GB/s)";
                    if (expVm.DownloadDoneGb >= expVm.DownloadTotalGb - 0.001f)
                    {
                        expVm.DownloadDoneGb = expVm.DownloadTotalGb;
                        expVm.DownloadTotalGb = 0f;
                        expVm.Status = MsrVmStatus.Provisioning;
                        expVm.LifecycleProgress = 0f;
                        expVm.LifecycleDurationSec = MsrHypervisorContext.ComputeContractCloneSeconds(c);
                        expVm.StatusNote = "Queued (cloning template)";
                        MsrLivingVmSim.InitSpawnedVmStorage(c, expVm);
                    }
                }
                else if (c.Phase == MsrContractPhase.Downloading)
                {
                    c.LastTransferRateGBps = rateGBps;
                    c.TransferBottleneck = bottle;
                    c.TransferDoneGb = Math.Min(c.TransferTotalGb, c.TransferDoneGb + rateGBps * dt);
                    c.HealthNote = $"Downloading {c.TransferFraction * 100f:F0}% via {bottle}";

                    for (int v = 0; v < c.Vms.Count; v++)
                    {
                        c.Vms[v].Status = MsrVmStatus.Downloading;
                        c.Vms[v].StatusNote = $"Ingesting {c.TransferFraction * 100f:F0}%";
                    }

                    if (c.TransferDoneGb >= c.TransferTotalGb - 0.001f)
                    {
                        c.TransferDoneGb = c.TransferTotalGb;
                        c.LastTransferRateGBps = 0f;
                        c.TransferBottleneck = string.Empty;
                        c.Phase = MsrContractPhase.Running;
                        c.HealthNote = "Template downloaded — cloning VMs from SAN...";
                        MsrLivingVmSim.InitContractPostDownloadStorage(c);
                        float cloneSec = MsrHypervisorContext.ComputeContractCloneSeconds(c);
                        for (int v = 0; v < c.Vms.Count; v++)
                        {
                            c.Vms[v].Status = MsrVmStatus.Provisioning;
                            c.Vms[v].LifecycleProgress = 0f;
                            c.Vms[v].LifecycleDurationSec = cloneSec;
                            c.Vms[v].StatusNote = "Queued (cloning template)";
                        }
                    }
                }
                else if (c.Phase == MsrContractPhase.Uploading)
                {
                    c.LastTransferRateGBps = rateGBps;
                    c.TransferBottleneck = bottle;
                    c.TransferDoneGb = Math.Min(c.TransferTotalGb, c.TransferDoneGb + rateGBps * dt);
                    c.HealthNote = $"Uploading results {c.TransferFraction * 100f:F0}% via {bottle}";

                    if (c.TransferDoneGb >= c.TransferTotalGb - 0.001f)
                    {
                        MsrContractBillingService.CompleteBatchContract(c, toRemove);
                    }
                }
                else if (c.Phase == MsrContractPhase.Terminating)
                {
                    c.LastTransferRateGBps = rateGBps;
                    c.TransferBottleneck = bottle;
                    c.TransferDoneGb = Math.Min(c.TransferTotalGb, c.TransferDoneGb + rateGBps * dt);
                    float frac = c.TransferFraction;
                    c.HealthNote = $"Offboarding VMs & SAN ({frac * 100f:F0}% via {bottle})";

                    // Progressively drain & shut down VMs one by one as the customer migrates off-world!
                    int initialVms = Math.Max(1, Mathf.RoundToInt(c.NextScalingTimerSec));
                    int desiredStillActive = frac >= 0.999f ? 0 : Math.Max(0, Mathf.CeilToInt(initialVms * (1f - frac)));
                    int activeNow = c.ActiveVmCount;
                    for (int v = c.Vms.Count - 1; v >= 0 && activeNow > desiredStillActive; v--)
                    {
                        MsrVmInstance vm = c.Vms[v];
                        if (vm.Status == MsrVmStatus.ShuttingDown) continue;
                        vm.Status = MsrVmStatus.ShuttingDown;
                        vm.LifecycleProgress = 0f;
                        vm.LifecycleDurationSec = 3.5f;
                        vm.StatusNote = "Offboarding off-world 0%";
                        activeNow--;
                    }

                    if (c.TransferDoneGb >= c.TransferTotalGb - 0.001f)
                    {
                        c.TransferDoneGb = c.TransferTotalGb;
                        c.HealthNote = "SAN exported — shutting down final VMs...";
                    }
                }
            }
        }

        public static void TickNetworkLiveMigrations(MsrNetworkBucket net, List<MsrActiveContract> contracts, float dt)
        {
            _migratingScratch.Clear();
            var migrating = _migratingScratch;
            for (int i = 0; i < contracts.Count; i++)
            {
                MsrActiveContract c = contracts[i];
                if (c.Phase == MsrContractPhase.Migrating &&
                    (c.MigratingToScopeId == 0L || c.MigratingToScopeId == net.ScopeId))
                    migrating.Add(c);
            }

            if (migrating.Count == 0) return;

            float lanTotalGBps = net.TotalLanFabricGbps / 8f;
            float perMigLanGBps = lanTotalGBps > 0.001f ? (lanTotalGBps / migrating.Count) : 0f;

            for (int i = 0; i < migrating.Count; i++)
            {
                MsrActiveContract c = migrating[i];
                string src = c.GroupName;
                string dst = c.MigratingToGroup;

                float srcSanGBps = net.StorageIoByGroup.TryGetValue(src, out float sIo) ? sIo : 0f;
                float dstSanGBps = net.StorageIoByGroup.TryGetValue(dst, out float dIo) ? dIo : 0f;

                if (lanTotalGBps <= 0.001f)
                {
                    c.LastMigrationRateGBps = 0f;
                    c.MigrationBottleneck = "LAN Offline";
                    continue;
                }
                if (srcSanGBps <= 0.001f)
                {
                    c.LastMigrationRateGBps = 0f;
                    c.MigrationBottleneck = "Source SAN Offline";
                    continue;
                }
                if (dstSanGBps <= 0.001f || !net.ComputeByGroup.ContainsKey(dst))
                {
                    c.LastMigrationRateGBps = 0f;
                    c.MigrationBottleneck = $"Dest '{dst}' Offline";
                    continue;
                }
                if (net.SanFullGroups.Contains(dst))
                {
                    c.LastMigrationRateGBps = 0f;
                    c.MigrationBottleneck = $"Dest '{dst}' SAN FULL";
                    continue;
                }

                float rate = Math.Min(perMigLanGBps, Math.Min(srcSanGBps, dstSanGBps));
                if (perMigLanGBps <= srcSanGBps && perMigLanGBps <= dstSanGBps)
                    c.MigrationBottleneck = $"LAN {rate:F2} GB/s";
                else if (srcSanGBps <= dstSanGBps)
                    c.MigrationBottleneck = $"Src SAN {rate:F2} GB/s";
                else
                    c.MigrationBottleneck = $"Dst SAN {rate:F2} GB/s";

                c.LastMigrationRateGBps = rate;
                c.MigrationDoneGb = Math.Min(c.MigrationTotalGb, c.MigrationDoneGb + rate * dt);

                net.ActiveLanTrafficGBps += rate;
                net.StorageActiveIoByGroup[src] = (net.StorageActiveIoByGroup.TryGetValue(src, out float curS) ? curS : 0f) + rate;
                net.StorageActiveIoByGroup[dst] = (net.StorageActiveIoByGroup.TryGetValue(dst, out float curD) ? curD : 0f) + rate;

                if (c.MigrationDoneGb >= c.MigrationTotalGb - 0.001f)
                {
                    // Atomic zero-downtime cutover to destination Cluster & VLAN!
                    c.GroupName = dst;
                    c.VlanId = c.MigratingToVlanId > 0 ? c.MigratingToVlanId : 1;
                    c.MigratingToGroup = string.Empty;
                    c.MigratingToScopeId = 0L;
                    c.MigratingToVlanId = 1;
                    c.MigrationDoneGb = 0f;
                    c.MigrationTotalGb = 0f;
                    c.LastMigrationRateGBps = 0f;
                    c.MigrationBottleneck = string.Empty;
                    c.Phase = MsrContractPhase.Running;
                    c.HealthNote = $"Migrated seamlessly to '{dst}' (VLAN {c.VlanId})";
                    for (int v = 0; v < c.Vms.Count; v++)
                    {
                        c.Vms[v].HostComputeRefId = 0L; // re-bin-pack on destination Group immediately below!
                        c.Vms[v].IsHostPinned = false; // previous source-group host pin cannot carry across groups
                        if (c.Vms[v].Status == MsrVmStatus.Migrating)
                            c.Vms[v].Status = MsrVmStatus.Running;
                    }
                }
            }
        }

        public static void TickCrossSiteLiveMigrations(
            List<MsrNetworkBucket> allBuckets,
            Dictionary<MsrNetworkBucket, List<MsrActiveContract>> contractsByBucket,
            Stack<List<MsrActiveContract>> contractListPool,
            float dt)
        {
            _crossSiteMigsScratch.Clear();
            for (int b = 0; b < allBuckets.Count; b++)
            {
                MsrNetworkBucket bk = allBuckets[b];
                if (!contractsByBucket.TryGetValue(bk, out var list) || list == null) continue;
                for (int i = 0; i < list.Count; i++)
                {
                    MsrActiveContract c = list[i];
                    if (c.Phase == MsrContractPhase.Migrating && c.MigratingToScopeId != 0L && c.MigratingToScopeId != bk.ScopeId)
                        _crossSiteMigsScratch.Add((c, bk));
                }
            }

            if (_crossSiteMigsScratch.Count == 0) return;
            int migCount = _crossSiteMigsScratch.Count;

            for (int i = 0; i < migCount; i++)
            {
                var (c, srcBucket) = _crossSiteMigsScratch[i];
                string srcCluster = c.GroupName;
                string dstCluster = c.MigratingToGroup;
                int srcVlanId = MsrVlanConfig.ClampVlanId(c.VlanId);
                int dstVlanId = MsrVlanConfig.ClampVlanId(c.MigratingToVlanId);

                if (!MsrSiteTunnelService.FindTunnelBetweenBuckets(
                        allBuckets, srcBucket.ScopeId, c.MigratingToScopeId,
                        out _, out MsrNetworkBucket dstBucket, out _, out MsrTunnelStatus tStatus, out string tNote))
                {
                    c.LastMigrationRateGBps = 0f;
                    c.MigrationBottleneck = tNote;
                    continue;
                }

                if (!MsrSiteTunnelService.IsTunnelUp(tStatus))
                {
                    c.LastMigrationRateGBps = 0f;
                    c.MigrationBottleneck = tNote;
                    continue;
                }
                if (c.RequiresBlackBoxL2 && tStatus != MsrTunnelStatus.UpHardenedL2)
                {
                    c.LastMigrationRateGBps = 0f;
                    c.MigrationBottleneck = "BLOCKED: Black-Box L2 requires Hardened L2 <-> L2 tunnel";
                    continue;
                }

                float srcSanGBps = srcBucket.StorageIoByGroup.TryGetValue(srcCluster, out float sIo) ? sIo : 0f;
                float dstSanGBps = dstBucket.StorageIoByGroup.TryGetValue(dstCluster, out float dIo) ? dIo : 0f;
                if (srcSanGBps <= 0.001f)
                {
                    c.LastMigrationRateGBps = 0f;
                    c.MigrationBottleneck = "Source SAN Offline";
                    continue;
                }
                if (dstSanGBps <= 0.001f || !dstBucket.ComputeByGroup.ContainsKey(dstCluster))
                {
                    c.LastMigrationRateGBps = 0f;
                    c.MigrationBottleneck = $"Dest '{dstCluster}' Offline";
                    continue;
                }
                if (dstBucket.SanFullGroups.Contains(dstCluster))
                {
                    c.LastMigrationRateGBps = 0f;
                    c.MigrationBottleneck = $"Dest '{dstCluster}' SAN FULL";
                    continue;
                }

                MsrVeClusterConfig srcCfg = MsrHypervisorContext.FindClusterConfig(srcBucket.ScopeId, srcCluster);
                MsrVlanConfig srcVlan = srcCfg != null ? srcCfg.GetVlan(srcVlanId) : null;
                MsrVeClusterConfig dstCfg = MsrHypervisorContext.FindClusterConfig(dstBucket.ScopeId, dstCluster);
                MsrVlanConfig dstVlan = dstCfg != null ? dstCfg.GetVlan(dstVlanId) : null;
                if (srcVlan != null && srcVlan.RoutingMode == MsrVlanRoutingMode.InternalSanOnly)
                {
                    c.LastMigrationRateGBps = 0f;
                    c.MigrationBottleneck = $"Src VLAN {srcVlan.VlanId} Internal/SAN-Only";
                    continue;
                }
                if (dstVlan != null && dstVlan.RoutingMode == MsrVlanRoutingMode.InternalSanOnly)
                {
                    c.LastMigrationRateGBps = 0f;
                    c.MigrationBottleneck = $"Dst VLAN {dstVlan.VlanId} Internal/SAN-Only";
                    continue;
                }

                float srcQosFrac = (srcVlan != null ? srcVlan.WanQosCapPct : 100) * 0.01f;
                float dstQosFrac = (dstVlan != null ? dstVlan.WanQosCapPct : 100) * 0.01f;
                float srcWanCeilingGBps = Math.Max(0f, (srcBucket.TotalWanBandwidthGbps * srcQosFrac) / 8f - srcBucket.ActiveWanTrafficGBps);
                float dstWanCeilingGBps = Math.Max(0f, (dstBucket.TotalWanBandwidthGbps * dstQosFrac) / 8f - dstBucket.ActiveWanTrafficGBps);
                float srcFreeWan = Math.Max(srcBucket.TotalWanBandwidthGbps * srcQosFrac * 0.25f / 8f, srcWanCeilingGBps) / migCount;
                float dstFreeWan = Math.Max(dstBucket.TotalWanBandwidthGbps * dstQosFrac * 0.25f / 8f, dstWanCeilingGBps) / migCount;
                float tunnelCompMult = MsrResearchEngine.IsUnlocked(MsrResearchNodeId.TunnelCompT4) ? 1.50f : 1.0f;

                float rateGBps = Math.Min(Math.Min(srcFreeWan, dstFreeWan) * tunnelCompMult, Math.Min(srcSanGBps, dstSanGBps));
                if (rateGBps <= 0.001f)
                {
                    c.LastMigrationRateGBps = 0f;
                    c.MigrationBottleneck = "Cross-Site WAN/SAN saturated";
                    continue;
                }

                c.LastMigrationRateGBps = rateGBps;
                c.MigrationDoneGb = Math.Min(c.MigrationTotalGb, c.MigrationDoneGb + rateGBps * dt);
                string tag = tStatus == MsrTunnelStatus.UpHardenedL2 ? "L2 Tunnel" : "L1 Tunnel";
                c.MigrationBottleneck = $"{tag} {rateGBps:F2} GB/s";

                srcBucket.ActiveWanTrafficGBps += rateGBps;
                srcBucket.ActiveLanTrafficGBps += rateGBps;
                srcBucket.StorageActiveIoByGroup[srcCluster] = (srcBucket.StorageActiveIoByGroup.TryGetValue(srcCluster, out float curSIo) ? curSIo : 0f) + rateGBps;

                dstBucket.ActiveWanTrafficGBps += rateGBps;
                dstBucket.ActiveLanTrafficGBps += rateGBps;
                dstBucket.StorageActiveIoByGroup[dstCluster] = (dstBucket.StorageActiveIoByGroup.TryGetValue(dstCluster, out float curDIo) ? curDIo : 0f) + rateGBps;

                // Reserve proportional destination SAN footprint during in-flight transfer
                dstBucket.StorageUsedTbByGroup[dstCluster] = (dstBucket.StorageUsedTbByGroup.TryGetValue(dstCluster, out float dUsed) ? dUsed : 0f) + c.TotalStorageTb;
                dstBucket.StorageLiveTbByGroup[dstCluster] = (dstBucket.StorageLiveTbByGroup.TryGetValue(dstCluster, out float dLive) ? dLive : 0f) + c.TotalLiveStorageTb * c.MigrationFraction;

                if (c.MigrationDoneGb >= c.MigrationTotalGb - 0.001f)
                {
                    c.GroupName = dstCluster;
                    c.VlanId = dstVlanId;
                    c.AnchorRackRefId = FindClusterAnchorRackIdInBucket(dstBucket, dstCluster);
                    c.MigratingToGroup = string.Empty;
                    c.MigratingToScopeId = 0L;
                    c.MigratingToVlanId = 1;
                    c.MigrationDoneGb = 0f;
                    c.MigrationTotalGb = 0f;
                    c.LastMigrationRateGBps = 0f;
                    c.MigrationBottleneck = string.Empty;
                    c.Phase = MsrContractPhase.Running;
                    c.HealthNote = $"Cross-site migrated -> '{dstCluster}' (VLAN {dstVlanId})";

                    for (int v = 0; v < c.Vms.Count; v++)
                    {
                        c.Vms[v].HostComputeRefId = 0L;
                        c.Vms[v].IsHostPinned = false;
                        if (c.Vms[v].Status == MsrVmStatus.Migrating)
                            c.Vms[v].Status = MsrVmStatus.Running;
                    }

                    if (contractsByBucket.TryGetValue(srcBucket, out var srcList))
                        srcList.Remove(c);
                    if (!contractsByBucket.TryGetValue(dstBucket, out var dstList))
                    {
                        dstList = contractListPool.Count > 0 ? contractListPool.Pop() : new List<MsrActiveContract>(16);
                        contractsByBucket[dstBucket] = dstList;
                    }
                    dstList.Add(c);
                    MsrHypervisorContext.StateRevision++;
                }
            }
        }

        private static long FindClusterAnchorRackIdInBucket(MsrNetworkBucket bucket, string clusterName)
        {
            if (bucket == null) return 0L;
            if (bucket.ComputeByGroup.TryGetValue(clusterName, out var hosts) && hosts != null && hosts.Count > 0 && hosts[0].Rack != null)
                return hosts[0].Rack.ReferenceId;
            if (bucket.ScopeId > 0L) return bucket.ScopeId;
            return bucket.Racks.Count > 0 ? bucket.Racks[0].ReferenceId : 0L;
        }
    }
}
