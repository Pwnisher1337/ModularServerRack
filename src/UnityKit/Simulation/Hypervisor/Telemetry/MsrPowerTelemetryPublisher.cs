using System;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Step D of the 0.5 s tick: computes per-component live watts (CPU, RAM, GPU, SSD I/O, LAN, WAN, Firewall)
    /// and derives unified watt-proportional UnitLoadFactor &amp; RackLoadFactor for heat, audio, LEDs, and IC10 Ratio.
    /// </summary>
    internal static class MsrPowerTelemetryPublisher
    {
        public static void ApplyRackLoads(MsrNetworkBucket net)
        {
            // 1. 2U Compute Servers: independent per-component CPU, RAM, and GPU watts
            foreach (var kv in net.ComputeByGroup)
            {
                for (int i = 0; i < kv.Value.Count; i++)
                {
                    MsrComputeHostSlot h = kv.Value[i];
                    long hostId = h.Host.HostRefId;

                    float liveCpuRatio = h.Cap.CpuMhz > 1f ? Mathf.Clamp01(h.DeliveredCpuMhz / h.Cap.CpuMhz) : 0f;
                    float liveRamRatio = h.Cap.RamGb > 0 ? Mathf.Clamp01(h.LiveRamGb / h.Cap.RamGb) : 0f;
                    float liveGpuRatio = h.Cap.GpuMhz > 1f ? Mathf.Clamp01(h.DeliveredGpuMhz / h.Cap.GpuMhz) : 0f;

                    float unitWatts = h.Cap.IdleWatts
                                    + h.Cap.CpuDeltaWatts * liveCpuRatio
                                    + h.Cap.RamDeltaWatts * liveRamRatio
                                    + h.Cap.GpuDeltaWatts * liveGpuRatio;
                    float unitDeltaPeak = h.Cap.PeakLoadWatts - h.Cap.IdleWatts;
                    float unitLoad = unitDeltaPeak > 0.01f
                        ? Mathf.Clamp01((unitWatts - h.Cap.IdleWatts) / unitDeltaPeak)
                        : 0f;

                    MsrHypervisorContext.UnitLoadByRefId[hostId] = unitLoad;
                    MsrHypervisorContext.HostLiveCpuMhzByRefId[hostId] = h.DeliveredCpuMhz;
                    MsrHypervisorContext.HostAllocatedVcpuByRefId[hostId] = Math.Max(0, h.MaxVcpu - h.FreeCpu);
                    MsrHypervisorContext.HostLiveGpuMhzByRefId[hostId] = h.DeliveredGpuMhz;
                    MsrHypervisorContext.HostAllocatedVgpuByRefId[hostId] = Math.Max(0, h.MaxVgpu - h.FreeGpuCores);
                    MsrHypervisorContext.HostCpuDelayMsByRefId[hostId] = h.HostCpuDelayMs;
                    MsrHypervisorContext.HostGpuDelayMsByRefId[hostId] = h.HostGpuDelayMs;

                    bool compBusy = unitLoad > 0.01f;
                    bool compWarn = (h.TotalCpuMhz > 1f && h.UsedCpuMhz > h.TotalCpuMhz * 1.01f)
                                 || (h.TotalGpuMhz > 1f && h.UsedGpuMhz > h.TotalGpuMhz * 1.01f)
                                 || h.HostCpuDelayMs > 25f
                                 || h.HostGpuDelayMs > 25f;
                    bool compMaint = h.IsDraining || MsrHypervisorContext.GetHostMaintenanceState(hostId) != MsrHostMaintenanceState.Active;
                    if (MsrHypervisorContext.VmsByHostRefId.TryGetValue(hostId, out var hostVms) && hostVms.Count > 0)
                    {
                        compBusy = true;
                        for (int vi = 0; vi < hostVms.Count; vi++)
                        {
                            if (hostVms[vi].Status == MsrVmStatus.Degraded || hostVms[vi].Status == MsrVmStatus.Offline)
                            {
                                compWarn = true;
                                break;
                            }
                        }
                    }
                    MsrHypervisorContext.UnitLedFlagsByRefId[hostId] = (byte)(
                        (compBusy ? MsrHypervisorEngine.LedFlagBusy : 0) |
                        (compWarn ? MsrHypervisorEngine.LedFlagWarn : 0) |
                        (compMaint ? MsrHypervisorEngine.LedFlagMaint : 0));
                }
            }

            // 2. 2U Storage Servers: per-server load, watts & LEDs driven purely by THAT server's LiveIoGbps (idle servers stay idle!)
            bool rdSanStalled = MsrResearchEngine.AnyActiveStorageStalled();

            foreach (var kv in net.StorageByGroup)
            {
                bool rdComputeBusy = net.RdActiveGroups.Contains(kv.Key);
                bool rdTransferBusy = net.RdTransferGroups.Contains(kv.Key);

                for (int i = 0; i < kv.Value.Count; i++)
                {
                    IMsrStorageHost sHost = kv.Value[i];
                    MsrUnitCapacity sCap = net.UnitCapByRefId.TryGetValue(sHost.HostRefId, out MsrUnitCapacity cachedStorCap)
                        ? cachedStorCap
                        : sHost.ComputeHostCapacity();

                    MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(sHost.HostRefId);
                    float srvCapIo = arr != null && arr.EffectiveIoGbps > 0.01f ? arr.EffectiveIoGbps : sCap.StorageThroughputGbps;
                    float srvActIo = arr != null ? arr.LiveIoGbps : 0f;
                    if (arr != null)
                    {
                        float delayEvalIo = Mathf.Max(0f, arr.LiveIoGbps - arr.BackgroundMoveIoGbps);
                        float fill01 = arr.UsableTb > 0.01f ? (arr.LiveUsedTb / arr.UsableTb) : 0f;
                        arr.ArraySanIoDelayMs = MsrStorageArrayMath.ComputeArraySanIoDelayMs(delayEvalIo, srvCapIo, arr.IsSanFull, fill01);
                    }
                    bool isStandby = arr != null && arr.IsNvmeStandby;
                    float liveSanIoRatio = (!isStandby && srvCapIo > 0.01f) ? Mathf.Clamp01(srvActIo / srvCapIo) : 0f;

                    float effIdleWatts = isStandby
                        ? (sCap.IdleWatts * MsrStorageArrayMath.NvmeStandbyIdleWattFactor)
                        : sCap.IdleWatts;
                    float unitWatts = effIdleWatts + (isStandby ? 0f : (sCap.SsdDeltaWatts * liveSanIoRatio));
                    float unitDeltaPeak = sCap.PeakLoadWatts - sCap.IdleWatts;
                    float storLoad = (!isStandby && unitDeltaPeak > 0.01f)
                        ? Mathf.Clamp01((unitWatts - sCap.IdleWatts) / unitDeltaPeak)
                        : 0f;

                    bool arrFault = arr != null && (arr.Health == MsrArrayHealth.Degraded || arr.Health == MsrArrayHealth.Offline || arr.IsSanFull || arr.IsSanHigh);
                    bool storBusy = !isStandby && (storLoad > 0.005f || (unitDeltaPeak > 0.01f && srvActIo > 0.005f) || (arr != null && arr.IsAnyRebuildActive));
                    bool storDriveFault = sCap.WarnDriveCount > 0 || sCap.FailedDriveCount > 0;
                    bool storMaint = MsrHypervisorContext.GetHostMaintenanceState(sHost.HostRefId) != MsrHostMaintenanceState.Active;
                    byte storFlags = (byte)(
                        (storBusy ? MsrHypervisorEngine.LedFlagBusy : 0) |
                        ((arrFault || storDriveFault || (rdSanStalled && (rdComputeBusy || rdTransferBusy))) ? MsrHypervisorEngine.LedFlagWarn : 0) |
                        (storMaint ? MsrHypervisorEngine.LedFlagMaint : 0));

                    MsrHypervisorContext.StorageServerLoadByRefId[sHost.HostRefId] = storLoad;
                    MsrHypervisorContext.UnitLoadByRefId[sHost.HostRefId] = storLoad;
                    MsrHypervisorContext.UnitLedFlagsByRefId[sHost.HostRefId] = storFlags;
                }
            }

            // 3. 1U Network Chassis (LAN + WAN + Firewall 8->18 W) & Rack-Level Thermal LoadFactor
            float liveWanRatio = net.TotalWanBandwidthGbps > 0.01f
                ? Mathf.Clamp01((net.ActiveWanTrafficGBps * 8f) / net.TotalWanBandwidthGbps)
                : 0f;
            float liveLanRatio = net.TotalLanFabricGbps > 0.01f
                ? Mathf.Clamp01((net.ActiveLanTrafficGBps * 8f) / net.TotalLanFabricGbps)
                : 0f;
            float fwRatio = Mathf.Max(liveLanRatio, liveWanRatio);

            for (int r = 0; r < net.Racks.Count; r++)
            {
                MsrRack12U rack = net.Racks[r];
                rack.RefreshChildHardwareWarnCache();
                var structs = rack.RailBoard?.Structures;
                bool prevRackBusy = rack.Thermal.LoadFactor > 0.01f;
                bool rackActive = rack.IsEffectivelyOnline;

                if (!rackActive || structs == null || structs.Count == 0)
                {
                    rack.Thermal.LoadFactor = 0f;
                    if (prevRackBusy) rack.MarkLedsDirty();
                    continue;
                }

                float rackIdleWatts = MsrHardwareSpecs.RackBaseIdleWatts;
                float rackPeakWatts = MsrHardwareSpecs.RackBaseIdleWatts;
                float rackCurrentWatts = MsrHardwareSpecs.RackBaseIdleWatts;
                int mountedServerCount = 0;
                bool anyUnitLedChanged = false;

                for (int i = 0; i < structs.Count; i++)
                {
                    if (!(structs[i] is MsrRackUnit unit) || unit.IsBeingDestroyed) continue;
                    if (unit is MsrComputeServer || unit is MsrStorageServer || unit is MsrNetworkChassis || unit is MsrNetworkApplianceBase)
                        mountedServerCount++;
                    else if (unit is IMsrComputeHostContainer hc)
                        mountedServerCount += hc.LanPortDemand;
                    MsrUnitCapacity uCap = net.UnitCapByRefId.TryGetValue(unit.ReferenceId, out MsrUnitCapacity cachedCap)
                        ? cachedCap
                        : MsrHardwareSpecs.ComputeUnitCapacity(unit);
                    float unitWatts;

                    if (unit is MsrNetworkChassis)
                    {
                        unitWatts = uCap.IdleWatts
                                  + uCap.LanDeltaWatts * liveLanRatio
                                  + uCap.WanDeltaWatts * liveWanRatio
                                  + uCap.FirewallDeltaWatts * fwRatio;
                        float netDeltaPeak = uCap.PeakLoadWatts - uCap.IdleWatts;
                        float netUnitLoad = netDeltaPeak > 0.01f
                            ? Mathf.Clamp01((unitWatts - uCap.IdleWatts) / netDeltaPeak)
                            : 0f;
                        bool netUnitBusy = netDeltaPeak > 0.01f &&
                            (netUnitLoad > 0.005f || net.ActiveLanTrafficGBps > 0.005f || net.ActiveWanTrafficGBps > 0.005f);

                        MsrHypervisorContext.UnitLoadByRefId[unit.ReferenceId] = netUnitLoad;
                        MsrHypervisorContext.UnitLedFlagsByRefId[unit.ReferenceId] =
                            (byte)((netUnitBusy ? MsrHypervisorEngine.LedFlagBusy : 0) | (net.LanShortfall ? MsrHypervisorEngine.LedFlagWarn : 0));
                    }
                    else if (unit is MsrNetworkApplianceBase app)
                    {
                        float appRatio = 0f;
                        bool appWarn = false;
                        if (app is MsrAccessSwitch)
                        {
                            if (net.Fabric.AccessSwitchIndexByRefId.TryGetValue(app.ReferenceId, out int swIdx) && swIdx < net.Fabric.AccessSwitchCount)
                            {
                                MsrAccessSwitchNode sw = net.Fabric.AccessSwitches[swIdx];
                                appRatio = sw.UplinkGbps > 0.01f
                                    ? Mathf.Clamp01(sw.LiveUplinkTrafficGbps / sw.UplinkGbps)
                                    : liveLanRatio;
                                appWarn = sw.OversubscribedPorts > 0 || sw.IsUplinkSaturated || net.Fabric.Core.CoreRequiredMissing;
                            }
                            else
                            {
                                appRatio = liveLanRatio;
                                appWarn = net.LanShortfall;
                            }
                            unitWatts = uCap.IdleWatts + uCap.LanDeltaWatts * appRatio;
                        }
                        else if (app is MsrCoreSwitch)
                        {
                            appRatio = net.Fabric.Core.BackplaneUtilization01;
                            appWarn = net.Fabric.Core.TrunkShortfall || net.Fabric.Core.BackplaneSaturated;
                            unitWatts = uCap.IdleWatts + uCap.LanDeltaWatts * appRatio;
                        }
                        else if (app is MsrWanRouter)
                        {
                            appRatio = liveWanRatio;
                            appWarn = uCap.WanBandwidthGbps > 0.01f && !net.WanFabric.IsLinkUp;
                            unitWatts = uCap.IdleWatts + uCap.WanDeltaWatts * appRatio;
                        }
                        else if (app is MsrFirewallAppliance fwApp)
                        {
                            if (net.Fabric.TryGetFirewallNode(fwApp.ReferenceId, out MsrFirewallNode fn))
                            {
                                if (fn.IsDedicated)
                                {
                                    appRatio = fn.InspectedGbps > 0.01f ? Mathf.Clamp01(fn.LiveInspectedLoadGbps / fn.InspectedGbps) : 0f;
                                    appWarn = !fn.HasInstalledModule || fn.WanThrottleScale < 0.995f;
                                }
                                else
                                {
                                    appRatio = net.Fabric.Firewall.SharedUtilization01;
                                    appWarn = !fn.HasInstalledModule || net.Fabric.Firewall.SharedInspectionSaturated || net.Fabric.Firewall.SharedBridgedAirGapBroken;
                                }
                            }
                            else
                            {
                                appRatio = fwRatio;
                                appWarn = uCap.FirewallCount <= 0;
                            }
                            unitWatts = uCap.IdleWatts + uCap.FirewallDeltaWatts * appRatio;
                        }
                        else
                        {
                            unitWatts = uCap.IdleWatts;
                        }

                        float appDeltaPeak = uCap.PeakLoadWatts - uCap.IdleWatts;
                        float appLoad = appDeltaPeak > 0.01f
                            ? Mathf.Clamp01((unitWatts - uCap.IdleWatts) / appDeltaPeak)
                            : 0f;
                        bool appBusy = appDeltaPeak > 0.01f && appLoad > 0.005f;
                        MsrHypervisorContext.UnitLoadByRefId[unit.ReferenceId] = appLoad;
                        MsrHypervisorContext.UnitLedFlagsByRefId[unit.ReferenceId] =
                            (byte)((appBusy ? MsrHypervisorEngine.LedFlagBusy : 0) | (appWarn ? MsrHypervisorEngine.LedFlagWarn : 0));
                    }
                    else if (unit is MsrBladeChassis4U enclosure)
                    {
                        if (uCap.IdleWatts <= 0.01f && enclosure.SeatedHostCount == 0)
                        {
                            unitWatts = 0f;
                            MsrHypervisorContext.UnitLoadByRefId[enclosure.ReferenceId] = 0f;
                            MsrHypervisorContext.UnitLedFlagsByRefId[enclosure.ReferenceId] = 0;
                        }
                        else
                        {
                            float encCurrWatts = MsrHardwareSpecs.BladeChassis4UIdleWatts;
                            bool anyBladeBusy = false;
                            bool anyBladeWarn = false;
                            bool anyBladeMaint = false;
                            for (int b = 0; b < MsrBladeChassis4U.BayCount; b++)
                            {
                                MsrComputeBladeItem blade = enclosure.GetBladeInBay(b);
                                if (blade == null || blade.IsBeingDestroyed) continue;
                                MsrUnitCapacity bCap = net.UnitCapByRefId.TryGetValue(blade.ReferenceId, out MsrUnitCapacity cachedBladeCap)
                                    ? cachedBladeCap
                                    : blade.ComputeHostCapacity();
                                float bLoad = MsrHypervisorContext.GetUnitLoad(blade.ReferenceId);
                                encCurrWatts += Mathf.Lerp(bCap.IdleWatts, bCap.PeakLoadWatts, Mathf.Clamp01(bLoad));

                                byte bCurF = MsrHypervisorContext.GetUnitLedFlags(blade.ReferenceId);
                                if (MsrHypervisorContext.GetHostMaintenanceState(blade.ReferenceId) != MsrHostMaintenanceState.Active &&
                                    (bCurF & MsrHypervisorEngine.LedFlagMaint) == 0)
                                {
                                    bCurF |= MsrHypervisorEngine.LedFlagMaint;
                                    MsrHypervisorContext.UnitLedFlagsByRefId[blade.ReferenceId] = bCurF;
                                }
                                byte bPrevF = MsrHypervisorContext.PrevUnitLedFlagsByRefId.TryGetValue(blade.ReferenceId, out byte bpf) ? bpf : (byte)0;
                                if (bCurF != bPrevF) anyUnitLedChanged = true;
                                if ((bCurF & MsrHypervisorEngine.LedFlagBusy) != 0) anyBladeBusy = true;
                                if ((bCurF & MsrHypervisorEngine.LedFlagWarn) != 0) anyBladeWarn = true;
                                if ((bCurF & MsrHypervisorEngine.LedFlagMaint) != 0) anyBladeMaint = true;
                            }

                            unitWatts = encCurrWatts;
                            float encDeltaPeak = uCap.PeakLoadWatts - uCap.IdleWatts;
                            float encLoad = encDeltaPeak > 0.01f
                                ? Mathf.Clamp01((encCurrWatts - uCap.IdleWatts) / encDeltaPeak)
                                : 0f;
                            MsrHypervisorContext.UnitLoadByRefId[enclosure.ReferenceId] = encLoad;
                            MsrHypervisorContext.UnitLedFlagsByRefId[enclosure.ReferenceId] = (byte)(
                                (anyBladeBusy ? MsrHypervisorEngine.LedFlagBusy : 0) |
                                (anyBladeWarn ? MsrHypervisorEngine.LedFlagWarn : 0) |
                                (anyBladeMaint ? MsrHypervisorEngine.LedFlagMaint : 0));
                        }
                    }
                    else
                    {
                        float uLoad = MsrHypervisorContext.GetUnitLoad(unit.ReferenceId);
                        float effUnitIdle = uCap.IdleWatts;
                        if (unit is MsrStorageServer)
                        {
                            MsrStorageArrayState uArr = MsrHypervisorContext.GetStorageArrayState(unit.ReferenceId);
                            if (uArr != null && uArr.IsNvmeStandby)
                            {
                                effUnitIdle = uCap.IdleWatts * MsrStorageArrayMath.NvmeStandbyIdleWattFactor;
                                unitWatts = effUnitIdle;
                            }
                            else
                            {
                                unitWatts = Mathf.Lerp(uCap.IdleWatts, uCap.PeakLoadWatts, Mathf.Clamp01(uLoad));
                            }
                        }
                        else
                        {
                            unitWatts = Mathf.Lerp(uCap.IdleWatts, uCap.PeakLoadWatts, Mathf.Clamp01(uLoad));
                        }
                        if (MsrHypervisorContext.GetHostMaintenanceState(unit.ReferenceId) != MsrHostMaintenanceState.Active)
                        {
                            byte existingF = MsrHypervisorContext.GetUnitLedFlags(unit.ReferenceId);
                            MsrHypervisorContext.UnitLedFlagsByRefId[unit.ReferenceId] = (byte)(existingF | MsrHypervisorEngine.LedFlagMaint);
                        }

                        byte curFSingle = MsrHypervisorContext.GetUnitLedFlags(unit.ReferenceId);
                        byte prevFSingle = MsrHypervisorContext.PrevUnitLedFlagsByRefId.TryGetValue(unit.ReferenceId, out byte pfs) ? pfs : (byte)0;
                        if (curFSingle != prevFSingle) anyUnitLedChanged = true;

                        rackIdleWatts += effUnitIdle;
                        rackPeakWatts += uCap.PeakLoadWatts;
                        rackCurrentWatts += unitWatts;
                        continue;
                    }

                    byte curF = MsrHypervisorContext.GetUnitLedFlags(unit.ReferenceId);
                    byte prevF = MsrHypervisorContext.PrevUnitLedFlagsByRefId.TryGetValue(unit.ReferenceId, out byte pf) ? pf : (byte)0;
                    if (curF != prevF) anyUnitLedChanged = true;

                    rackIdleWatts += uCap.IdleWatts;
                    rackPeakWatts += uCap.PeakLoadWatts;
                    rackCurrentWatts += unitWatts;
                }

                float rackDeltaPeak = rackPeakWatts - rackIdleWatts;
                rack.Thermal.LoadFactor = rackDeltaPeak > 0.01f
                    ? Mathf.Clamp01((rackCurrentWatts - rackIdleWatts) / rackDeltaPeak)
                    : 0f;
                rack.Thermal.SyncCachedHardwareWatts(rack, rackIdleWatts, rackPeakWatts, mountedServerCount);
                bool curRackBusy = rack.Thermal.LoadFactor > 0.01f;
                if (anyUnitLedChanged || curRackBusy != prevRackBusy)
                    rack.MarkLedsDirty();
            }
        }
    }
}
