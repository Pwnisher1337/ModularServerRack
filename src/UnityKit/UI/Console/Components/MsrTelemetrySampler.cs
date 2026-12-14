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
        public float UsedGpuTf;
        public int UsedGpuVram;
        public float UsedSanTb;
        public float UsedSanIo;
        public float UsedWanGbps;

        public float CpuUtilPct;
        public float RamUtilPct;
        public float GpuUtilPct;
        public float SanUtilPct;
        public float WanUtilPct;
        public float PowerKw;
        public float MaxRackTempC;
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
            Latest = default;
        }

        public static MsrNetworkLiveSummary ComputeSummary(
            MsrNetworkSnapshot snap,
            List<MsrActiveContract> contracts,
            List<MsrHypervisorEngine.MsrRdVmEntry> rdVms)
        {
            var s = new MsrNetworkLiveSummary
            {
                WorstSlaPct = 100f
            };
            if (snap == null) return s;

            float payMult = MsrConfig.ContractPayoutMultiplier;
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
                    s.UsedGpuTf += c.TotalGpuTflops;
                    s.UsedGpuVram += c.TotalGpuVramGb;
                    s.UsedSanTb += c.TotalStorageTb;
                    s.UsedSanIo += c.TotalStorageIoGbps;
                    s.UsedWanGbps += c.TotalWanGbps;
                    if (c.PendingOrder != null) s.PendingOrders++;

                    if (c.Mode == MsrWorkloadMode.SlaContinuous &&
                        c.Phase != MsrContractPhase.Downloading &&
                        (c.Phase != MsrContractPhase.Terminating || c.IsInOffboardNotice))
                    {
                        s.HasSlaContract = true;
                        if (c.SlaHealth < s.WorstSlaPct) s.WorstSlaPct = c.SlaHealth;
                        if (c.IsSlaPayoutSuspended)
                            s.PausedSlaCount++;
                        else
                            s.SlaIncomePerHr += Math.Max(1, Mathf.RoundToInt(c.CurrentPayoutPerCycle * payMult));
                    }
                }
            }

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
                        s.UsedGpuTf += vm.GpuTflops;
                        s.UsedGpuVram += vm.GpuVramGb;
                    }
                }
            }

            long scopeId = MsrHypervisorEngine.GetNetworkScopeId(snap);
            for (int g = 0; g < snap.Groups.Count; g++)
                s.UsedSanTb += MsrResearchEngine.GetGroupRdStorageUsedTb(scopeId, snap.Groups[g].GroupName);

            s.CpuContention = snap.TotalCpuMhz > 1f && s.DemandCpuMhz > snap.TotalCpuMhz * 1.01f;
            s.CpuUtilPct = snap.TotalCpuMhz > 1f ? Mathf.Clamp(s.LiveCpuMhz / snap.TotalCpuMhz * 100f, 0f, 100f) : 0f;
            s.RamUtilPct = snap.TotalRamGb > 0 ? Mathf.Clamp((float)s.UsedRamGb / snap.TotalRamGb * 100f, 0f, 100f) : 0f;
            s.GpuUtilPct = snap.TotalGpuTflops > 0.01f ? Mathf.Clamp(s.UsedGpuTf / snap.TotalGpuTflops * 100f, 0f, 100f) : 0f;
            s.SanUtilPct = snap.TotalStorageTb > 0.01f ? Mathf.Clamp(s.UsedSanTb / snap.TotalStorageTb * 100f, 0f, 100f) : 0f;
            s.WanUtilPct = snap.TotalWanBandwidthGbps > 0.01f ? Mathf.Clamp(s.UsedWanGbps / snap.TotalWanBandwidthGbps * 100f, 0f, 100f) : 0f;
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
        }
    }
}
