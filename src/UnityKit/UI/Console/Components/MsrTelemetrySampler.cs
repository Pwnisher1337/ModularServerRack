using System;
using System.Collections.Generic;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Snapshot-derived whole-network live operational summary shared between the Overview
    /// NOC dashboard and the detachable Telemetry Monitor popup window.
    /// </summary>
    internal struct MsrNetworkLiveSummary
    {
        public int ActiveContracts;
        public int PendingOrders;
        public int TotalVms;
        public int RunningVms;
        public int RdVmCount;
        public int SlaIncomePerHr;
        public int PausedSlaCount;
        public float WorstSlaPct;
        public bool HasSlaContract;

        public float LiveCpuMhz;
        public float DemandCpuMhz;
        public bool CpuContention;
        public int UsedRamGb;
        public int UsedGpuCores;
        public int UsedGpuVram;
        public float UsedSanTb;
        public float UsedSanIo;
        public float UsedWanGbps;
        public float LiveRamGb;
        public float LiveGpuMhz;
        public float LiveSanTb;
        public float LiveSanIo;
        public float LiveSanReadIo;
        public float LiveSanWriteIo;
        public float LiveWanGbps;
        public float LiveLanGbps;
        public bool AnySanFull;
        public bool AnySanHigh;

        public float CpuUtilPct;
        public float RamUtilPct;
        public float GpuUtilPct;
        public float SanUtilPct;
        public float WanUtilPct;
        public float PowerKw;
        public float MaxRackTempC;
        public float MarketIndexPct;
        public float PortfolioLockPct;
    }

    /// <summary>
    /// Rolling time-series telemetry buffer fed on every console snapshot refresh (0.5s cadence,
    /// 120 samples = ~60 seconds of live history) powering Overview inline plots and detachable telemetry popups.
    /// </summary>
    internal sealed class MsrTelemetrySampler
    {
        public readonly MsrRingSeries PowerKw = new MsrRingSeries(120);
        public readonly MsrRingSeries MaxRackTempC = new MsrRingSeries(120);
        public readonly MsrRingSeries CpuUtilPct = new MsrRingSeries(120);
        public readonly MsrRingSeries RamUtilPct = new MsrRingSeries(120);
        public readonly MsrRingSeries GpuUtilPct = new MsrRingSeries(120);
        public readonly MsrRingSeries SanUtilPct = new MsrRingSeries(120);
        public readonly MsrRingSeries SlaIncomePerHr = new MsrRingSeries(120);
        public readonly MsrRingSeries WorstSlaPct = new MsrRingSeries(120);
        public readonly MsrRingSeries WanGbps = new MsrRingSeries(120);
        public readonly MsrRingSeries LanGbps = new MsrRingSeries(120);
        public readonly MsrRingSeries SanIoGBps = new MsrRingSeries(120);
        public readonly MsrRingSeries SanReadIoGBps = new MsrRingSeries(120);
        public readonly MsrRingSeries SanWriteIoGBps = new MsrRingSeries(120);
        public readonly MsrRingSeries MarketIndexPct = new MsrRingSeries(120);
        public readonly MsrRingSeries PortfolioLockPct = new MsrRingSeries(120);

        public MsrNetworkLiveSummary Latest { get; private set; }
        public int SampleCount => PowerKw.Count;

        public void Clear()
        {
            PowerKw.Clear();
            MaxRackTempC.Clear();
            CpuUtilPct.Clear();
            RamUtilPct.Clear();
            GpuUtilPct.Clear();
            SanUtilPct.Clear();
            SlaIncomePerHr.Clear();
            WorstSlaPct.Clear();
            WanGbps.Clear();
            LanGbps.Clear();
            SanIoGBps.Clear();
            SanReadIoGBps.Clear();
            SanWriteIoGBps.Clear();
            MarketIndexPct.Clear();
            PortfolioLockPct.Clear();
            Latest = default;
        }

        public static MsrNetworkLiveSummary ComputeSummary(
            MsrNetworkSnapshot snap,
            List<MsrActiveContract> contracts,
            List<MsrHypervisorEngine.MsrRdVmEntry> rdVms)
        {
            float mktIndexPct = MsrGlobalMarketEngine.CompositeMarketMultiplier * 100f;
            var s = new MsrNetworkLiveSummary
            {
                WorstSlaPct = 100f,
                MarketIndexPct = mktIndexPct,
                PortfolioLockPct = mktIndexPct
            };
            if (snap == null) return s;

            float payMult = MsrDifficultyProfile.EffectivePayoutMult;
            float liveRamGb = 0f, liveGpuMhz = 0f, liveSanTb = 0f, liveSanIo = 0f, liveSanReadIo = 0f, liveSanWriteIo = 0f, liveWanGbps = 0f, liveLanGbps = 0f;
            float lockedWeightedSum = 0f, lockedWeightTotal = 0f;
            if (contracts != null)
            {
                s.ActiveContracts = contracts.Count;
                for (int i = 0; i < contracts.Count; i++)
                {
                    MsrActiveContract c = contracts[i];
                    s.TotalVms += c.Vms.Count;
                    s.RunningVms += c.RunningVmCount;
                    s.LiveCpuMhz += c.TotalLiveCpuMhz;
                    s.DemandCpuMhz += c.TotalDemandCpuMhz;
                    s.UsedRamGb += c.TotalRamGb;
                    s.UsedGpuCores += c.TotalGpuCores;
                    s.UsedGpuVram += c.TotalGpuVramGb;
                    s.UsedSanTb += c.TotalStorageTb;
                    s.UsedSanIo += c.TotalStorageIoGbps;
                    s.UsedWanGbps += c.TotalWanGbps;
                    liveRamGb += c.TotalLiveRamGb;
                    liveGpuMhz += c.TotalLiveGpuMhz;
                    liveSanTb += c.TotalLiveStorageTb;
                    liveSanIo += c.TotalLiveStorageIoGbps;
                    liveSanReadIo += c.TotalLiveReadGBps;
                    liveSanWriteIo += c.TotalLiveWriteGBps;
                    liveWanGbps += c.TotalLiveWanGbps;
                    liveLanGbps += c.TotalLiveLanGbps;
                    if (c.Phase == MsrContractPhase.Downloading || c.Phase == MsrContractPhase.Uploading ||
                        (c.Phase == MsrContractPhase.Terminating && !c.IsInOffboardNotice))
                    {
                        float xfer = Math.Max(0f, c.LastTransferRateGBps);
                        liveSanIo += xfer;
                        if (c.Phase == MsrContractPhase.Downloading) liveSanWriteIo += xfer;
                        else liveSanReadIo += xfer;
                        liveWanGbps += xfer * 8f;
                        liveLanGbps += xfer * 8f;
                    }
                    if (c.Phase == MsrContractPhase.Migrating)
                    {
                        float mig = Math.Max(0f, c.LastMigrationRateGBps);
                        liveSanIo += mig * 2f;
                        liveSanReadIo += mig;
                        liveSanWriteIo += mig;
                        liveLanGbps += mig * 8f;
                    }
                    if (c.PendingOrder != null) s.PendingOrders++;

                    if (c.Mode == MsrWorkloadMode.SlaContinuous &&
                        c.Phase != MsrContractPhase.Downloading &&
                        (c.Phase != MsrContractPhase.Terminating || c.IsInOffboardNotice))
                    {
                        s.HasSlaContract = true;
                        float contractEffMult = MsrGlobalMarketEngine.GetContractEffectiveRateMultiplier(c);
                        float lockW = Math.Max(1f, c.CurrentPayoutPerCycle);
                        lockedWeightedSum += Math.Max(0.50f, c.LockedMarketRateMultiplier) * lockW;
                        lockedWeightTotal += lockW;
                        if (c.SlaHealth < s.WorstSlaPct) s.WorstSlaPct = c.SlaHealth;
                        if (c.IsSlaPayoutSuspended)
                            s.PausedSlaCount++;
                        else
                            s.SlaIncomePerHr += MsrMeteredBilling.GetDisplayLiveSlaRateInt(c, payMult, contractEffMult);
                    }
                }
            }
            if (lockedWeightTotal > 0.01f)
                s.PortfolioLockPct = (lockedWeightedSum / lockedWeightTotal) * 100f;

            if (rdVms != null)
            {
                s.RdVmCount = rdVms.Count;
                for (int i = 0; i < rdVms.Count; i++)
                {
                    MsrVmInstance vm = rdVms[i].Vm;
                    if (vm.IsHoldingPoolResources)
                    {
                        s.LiveCpuMhz += vm.LiveCpuMhz;
                        s.UsedRamGb += vm.RamGb;
                        s.UsedGpuCores += vm.GpuCores;
                        s.UsedGpuVram += vm.GpuVramGb;
                        liveRamGb += vm.LiveRamGb;
                        liveGpuMhz += vm.LiveGpuMhz;
                        liveSanIo += vm.LiveStorageIoGbps;
                        liveSanReadIo += vm.LiveStorageIoGbps * 0.45f;
                        liveSanWriteIo += vm.LiveStorageIoGbps * 0.55f;
                        liveWanGbps += vm.LiveWanGbps;
                        liveLanGbps += vm.LiveLanGbps;
                    }
                }
            }

            long scopeId = MsrHypervisorEngine.GetNetworkScopeId(snap);
            for (int g = 0; g < snap.Groups.Count; g++)
            {
                string gName = snap.Groups[g].GroupName;
                float rdTb = MsrResearchEngine.GetGroupRdStorageUsedTb(scopeId, gName);
                s.UsedSanTb += rdTb;
                liveSanTb += rdTb;

                MsrGroupAllocation gAlloc = MsrHypervisorEngine.ComputeGroupAllocation(snap, gName);
                if (gAlloc.IsSanFull) s.AnySanFull = true;
                if (gAlloc.IsSanHigh) s.AnySanHigh = true;
            }

            s.LiveRamGb = liveRamGb;
            s.LiveGpuMhz = liveGpuMhz;
            s.LiveSanTb = liveSanTb;
            s.LiveSanIo = liveSanIo;
            s.LiveSanReadIo = liveSanReadIo;
            s.LiveSanWriteIo = liveSanWriteIo;
            s.LiveWanGbps = liveWanGbps;
            s.LiveLanGbps = liveLanGbps;

            s.CpuContention = snap.TotalCpuMhz > 1f && s.DemandCpuMhz > snap.TotalCpuMhz * 1.01f;
            s.CpuUtilPct = snap.TotalCpuMhz > 1f ? Mathf.Clamp(s.LiveCpuMhz / snap.TotalCpuMhz * 100f, 0f, 100f) : 0f;
            s.RamUtilPct = snap.TotalRamGb > 0 ? Mathf.Clamp(liveRamGb / snap.TotalRamGb * 100f, 0f, 100f) : 0f;
            s.GpuUtilPct = snap.TotalGpuMhz > 1f ? Mathf.Clamp(liveGpuMhz / snap.TotalGpuMhz * 100f, 0f, 100f) : 0f;
            s.SanUtilPct = snap.TotalStorageTb > 0.01f ? Mathf.Clamp(liveSanTb / snap.TotalStorageTb * 100f, 0f, 100f) : 0f;
            s.WanUtilPct = snap.TotalWanBandwidthGbps > 0.01f ? Mathf.Clamp(liveWanGbps / snap.TotalWanBandwidthGbps * 100f, 0f, 100f) : 0f;
            s.PowerKw = snap.TotalWatts / 1000f;
            s.MaxRackTempC = snap.MaxRackTempC;
            return s;
        }

        public void RecordSample(MsrNetworkSnapshot snap)
        {
            if (snap == null) return;
            List<MsrActiveContract> contracts = MsrHypervisorEngine.GetContractsForSnapshot(snap);
            List<MsrHypervisorEngine.MsrRdVmEntry> rdVms = MsrHypervisorEngine.GetRdVmsForSnapshot(snap);
            MsrNetworkLiveSummary summary = ComputeSummary(snap, contracts, rdVms);
            Latest = summary;

            PowerKw.Push(summary.PowerKw);
            MaxRackTempC.Push(summary.MaxRackTempC);
            CpuUtilPct.Push(summary.CpuUtilPct);
            RamUtilPct.Push(summary.RamUtilPct);
            GpuUtilPct.Push(summary.GpuUtilPct);
            SanUtilPct.Push(summary.SanUtilPct);
            SlaIncomePerHr.Push(summary.SlaIncomePerHr);
            WorstSlaPct.Push(summary.WorstSlaPct);
            WanGbps.Push(summary.LiveWanGbps);
            LanGbps.Push(summary.LiveLanGbps);
            SanIoGBps.Push(summary.LiveSanIo);
            SanReadIoGBps.Push(summary.LiveSanReadIo);
            SanWriteIoGBps.Push(summary.LiveSanWriteIo);
            MarketIndexPct.Push(summary.MarketIndexPct);
            PortfolioLockPct.Push(summary.PortfolioLockPct);
        }
    }
}
