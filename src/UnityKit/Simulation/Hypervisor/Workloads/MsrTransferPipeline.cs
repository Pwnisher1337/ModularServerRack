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
        public static void TickNetworkWanTransfers(
            MsrNetworkBucket net, List<MsrActiveContract> contracts, float dt, List<MsrActiveContract> toRemove)
        {
            var activeTransfers = new List<(MsrActiveContract contract, MsrVmInstance expVm)>();
            float liveSlaWanGbps = 0f;

            for (int i = 0; i < contracts.Count; i++)
            {
                MsrActiveContract c = contracts[i];
                if (c.Phase == MsrContractPhase.Downloading || c.Phase == MsrContractPhase.Uploading)
                {
                    activeTransfers.Add((c, null));
                }
                else if (c.Phase == MsrContractPhase.Terminating)
                {
                    if (c.IsInOffboardNotice)
                    {
                        // Stage 1: Mandatory Notice Period — client stays live on your WAN & hosts while preparing migration
                        liveSlaWanGbps += c.TotalWanGbps;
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
                    }
                }
                else if (c.Phase == MsrContractPhase.Running || c.Phase == MsrContractPhase.Migrating)
                {
                    liveSlaWanGbps += c.TotalWanGbps;
                    for (int v = 0; v < c.Vms.Count; v++)
                        if (c.Vms[v].IsDownloadingExpansion)
                            activeTransfers.Add((c, c.Vms[v]));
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

                float rateGBps = Math.Min(perTransferWanGBps, groupSanGBps);
                string bottle = perTransferWanGBps <= groupSanGBps
                    ? $"WAN ({rateGBps:F2} GB/s)"
                    : $"SAN I/O ({rateGBps:F2} GB/s)";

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
            var migrating = new List<MsrActiveContract>();
            for (int i = 0; i < contracts.Count; i++)
                if (contracts[i].Phase == MsrContractPhase.Migrating)
                    migrating.Add(contracts[i]);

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
                    // Atomic zero-downtime cutover to destination Group!
                    c.GroupName = dst;
                    c.MigratingToGroup = string.Empty;
                    c.MigrationDoneGb = 0f;
                    c.MigrationTotalGb = 0f;
                    c.LastMigrationRateGBps = 0f;
                    c.MigrationBottleneck = string.Empty;
                    c.Phase = MsrContractPhase.Running;
                    c.HealthNote = $"Migrated seamlessly to '{dst}'";
                    for (int v = 0; v < c.Vms.Count; v++)
                    {
                        c.Vms[v].HostComputeRefId = 0L; // re-bin-pack on destination Group immediately below!
                        if (c.Vms[v].Status == MsrVmStatus.Migrating)
                            c.Vms[v].Status = MsrVmStatus.Running;
                    }
                }
            }
        }
    }
}
