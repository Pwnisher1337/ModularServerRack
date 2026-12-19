using System;
using System.Collections.Generic;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Enterprise SSD SMART TBW write-endurance physics and zero-GC 5-second batch flush.
    /// Drives only wear from actual SAN write traffic x thermal stress x difficulty/config multiplier
    /// x deterministic per-drive SplitMix64 variance ([0.80x, 1.20x]).
    /// </summary>
    internal static class MsrDiskWearService
    {
        public const float FlushIntervalSeconds = 5.0f;
        public const float OperationalWriteFraction = 0.40f;

        public static float GetEffectiveWearMultiplier() => MsrDifficultyProfile.EffectiveDiskWearMult;

        /// <summary>
        /// Aligns strictly with <see cref="MsrRackThermalState"/> thresholds:
        /// &lt;= 45 C (Nominal): 1.0x
        /// 45..60 C (Warm): linear 1.0x -&gt; 2.5x
        /// 60..75 C (Throttling): linear 2.5x -&gt; 6.0x
        /// &gt;= 75 C: clamped 6.0x
        /// </summary>
        public static float ComputeThermalWearMultiplier(float chassisTempC)
        {
            if (chassisTempC <= MsrRackThermalState.WarmTempC)
                return 1.0f;
            if (chassisTempC <= MsrRackThermalState.ThrottleTempC)
            {
                float t = (chassisTempC - MsrRackThermalState.WarmTempC) /
                          (MsrRackThermalState.ThrottleTempC - MsrRackThermalState.WarmTempC);
                return 1.0f + t * 1.5f;
            }
            if (chassisTempC <= MsrRackThermalState.ShutdownTempC)
            {
                float t = (chassisTempC - MsrRackThermalState.ThrottleTempC) /
                          (MsrRackThermalState.ShutdownTempC - MsrRackThermalState.ThrottleTempC);
                return 2.5f + t * 3.5f;
            }
            return 6.0f;
        }

        public static float ComputeDriveWearDelta(
            float groupWrittenGb,
            float driveThroughputGbps,
            float totalHealthyIoGBps,
            float driveEnduranceGb,
            float chassisTempC,
            float effectiveWearMult,
            long driveReferenceId,
            float flushWindowSec = FlushIntervalSeconds)
        {
            if (groupWrittenGb <= 0f || totalHealthyIoGBps <= 0.0001f || driveEnduranceGb <= 0.0001f || effectiveWearMult <= 0f)
                return 0f;

            float bayShareGb = groupWrittenGb * (driveThroughputGbps / totalHealthyIoGBps);
            float bayMaxPhysicalGb = flushWindowSec > 0f ? (driveThroughputGbps * flushWindowSec) : bayShareGb;
            float bayWrittenGb = Mathf.Min(bayShareGb, bayMaxPhysicalGb);
            float thermalMult = ComputeThermalWearMultiplier(chassisTempC);
            float variance = MsrComponentItem.ComputeDriveWearFactor(driveReferenceId);
            return (bayWrittenGb / driveEnduranceGb) * thermalMult * effectiveWearMult * variance;
        }

        /// <summary>
        /// Applies all accumulated write-only SAN Gigabytes to healthy seated SSDs across online Storage Servers.
        /// Runs once every 5.0 s with zero heap allocations.
        /// </summary>
        public static void FlushAccumulatedWear(List<MsrNetworkBucket> buckets, float flushWindowSec = FlushIntervalSeconds)
        {
            float wearMult = GetEffectiveWearMultiplier();
            if (wearMult <= 0f)
            {
                MsrHypervisorContext.StorageWrittenGbByScopedGroup.Clear();
                return;
            }
            if (buckets == null || buckets.Count == 0 || MsrHypervisorContext.StorageWrittenGbByScopedGroup.Count == 0)
                return;

            for (int b = 0; b < buckets.Count; b++)
            {
                MsrNetworkBucket net = buckets[b];
                if (net == null || net.StorageByGroup.Count == 0) continue;

                foreach (var kv in net.StorageByGroup)
                {
                    string groupName = kv.Key;
                    List<IMsrStorageHost> storList = kv.Value;
                    if (storList == null || storList.Count == 0) continue;

                    string scopedKey = MsrHypervisorContext.MakeScopedGroupKey(net.ScopeId, groupName);
                    if (string.IsNullOrEmpty(scopedKey)) continue;

                    if (!MsrHypervisorContext.StorageWrittenGbByScopedGroup.TryGetValue(scopedKey, out float groupWrittenGb) ||
                        groupWrittenGb <= 0.0001f)
                    {
                        if (groupWrittenGb > 0f)
                            MsrHypervisorContext.StorageWrittenGbByScopedGroup[scopedKey] = 0f;
                        continue;
                    }

                    // Consume accumulated written GB atomically for this 5s flush window
                    MsrHypervisorContext.StorageWrittenGbByScopedGroup[scopedKey] = 0f;

                    float totalHealthyIoGBps = net.StorageIoByGroup.TryGetValue(groupName, out float cachedIo) ? cachedIo : 0f;
                    if (totalHealthyIoGBps <= 0.0001f)
                    {
                        for (int i = 0; i < storList.Count; i++)
                        {
                            if (!(storList[i] is MsrStorageServer srv) || srv.Slots == null) continue;
                            int bayCount = Math.Min(srv.Slots.Count, MsrStorageServer.DriveBayCount);
                            for (int s = 0; s < bayCount; s++)
                            {
                                if (srv.Slots[s]?.Get() is MsrComponentItem drive &&
                                    drive.Kind == MsrComponentKind.Drive &&
                                    !drive.IsDriveFailed)
                                {
                                    totalHealthyIoGBps += MsrHardwareSpecs.GetDrive(drive.Tier).ThroughputGbps;
                                }
                            }
                        }
                    }
                    if (totalHealthyIoGBps <= 0.0001f) continue;

                    for (int i = 0; i < storList.Count; i++)
                    {
                        if (!(storList[i] is MsrStorageServer srv) || srv.IsBeingDestroyed || srv.Slots == null)
                            continue;

                        bool rackOnline = false;
                        float chassisTempC = 20f;
                        if (srv.TryGetMountedRack(out MsrRack12U rack) && rack != null)
                        {
                            rackOnline = rack.IsEffectivelyOnline;
                            if (rack.Thermal != null)
                                chassisTempC = rack.Thermal.ChassisTempC;
                        }
                        if (!rackOnline) continue;

                        float thermalMult = ComputeThermalWearMultiplier(chassisTempC);
                        int bayCount = Math.Min(srv.Slots.Count, MsrStorageServer.DriveBayCount);
                        bool srvStateChanged = false;
                        float lostTb = 0f;
                        float lostIo = 0f;
                        for (int s = 0; s < bayCount; s++)
                        {
                            if (!(srv.Slots[s]?.Get() is MsrComponentItem drive) ||
                                drive.Kind != MsrComponentKind.Drive ||
                                drive.IsDriveFailed)
                                continue;

                            MsrDriveSpec spec = MsrHardwareSpecs.GetDrive(drive.Tier);
                            float bayShareGb = groupWrittenGb * (spec.ThroughputGbps / totalHealthyIoGBps);
                            float bayMaxPhysicalGb = flushWindowSec > 0f ? (spec.ThroughputGbps * flushWindowSec) : bayShareGb;
                            float bayWrittenGb = Mathf.Min(bayShareGb, bayMaxPhysicalGb);
                            float variance = MsrComponentItem.ComputeDriveWearFactor(drive.ReferenceId);
                            float wearDelta = (bayWrittenGb / spec.EnduranceGb) * thermalMult * wearMult * variance;
                            if (wearDelta <= 0f) continue;

                            MsrDriveHealthState prevState = drive.DriveHealthState;
                            drive.SmartHealth01 = Mathf.Max(0f, drive.SmartHealth01 - wearDelta);
                            drive.OnSmartHealthUpdated(rackOnline, srv);
                            if (drive.DriveHealthState != prevState)
                            {
                                srvStateChanged = true;
                                if (drive.IsDriveFailed)
                                {
                                    lostTb += spec.CapacityTb;
                                    lostIo += spec.ThroughputGbps;
                                }
                            }
                        }

                        if (srvStateChanged)
                        {
                            net.UnitCapByRefId[srv.ReferenceId] = srv.ComputeHostCapacity();
                            if (lostTb > 0f && net.StorageTbByGroup.TryGetValue(groupName, out float curTb))
                                net.StorageTbByGroup[groupName] = Mathf.Max(0f, curTb - lostTb);
                            if (lostIo > 0f && net.StorageIoByGroup.TryGetValue(groupName, out float curIo))
                                net.StorageIoByGroup[groupName] = Mathf.Max(0f, curIo - lostIo);
                        }
                    }
                }
            }
        }
    }
}
