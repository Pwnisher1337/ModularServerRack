using System;
using System.Collections.Generic;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Enterprise SSD SMART TBW write-endurance physics and zero-GC 5-second per-bay batch flush.
    /// Drives only wear from actual LUN writes routed to their hosted MsrStorageArrayState bays
    /// x RAID write amp x degraded stress x thermal stress x difficulty mult x SplitMix64 silicon lottery ([0.50x..2.60x]).
    /// </summary>
    internal static class MsrDiskWearService
    {
        public const float FlushIntervalSeconds = 5.0f;
        public const float OperationalWriteFraction = 0.40f;

        public static float GetEffectiveWearMultiplier() => MsrDifficultyProfile.EffectiveDiskWearMult;

        public static float GetOperationalWriteFraction(MsrHostingPathKind path, MsrWorkloadMode mode, MsrVmClass vmClass)
            => MsrStorageArrayMath.GetOperationalWriteFraction(path, mode, vmClass);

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
            float bayWrittenGb,
            float driveThroughputGbps,
            float driveEnduranceGb,
            float chassisTempC,
            float effectiveWearMult,
            long driveReferenceId,
            float flushWindowSec = FlushIntervalSeconds)
        {
            if (bayWrittenGb <= 0f || driveEnduranceGb <= 0.0001f || effectiveWearMult <= 0f)
                return 0f;

            float bayMaxPhysicalGb = flushWindowSec > 0f ? (driveThroughputGbps * flushWindowSec) : bayWrittenGb;
            float clampedGb = Mathf.Min(bayWrittenGb, bayMaxPhysicalGb);
            float thermalMult = ComputeThermalWearMultiplier(chassisTempC);
            float variance = MsrStorageArrayMath.ComputeDriveWearFactor(driveReferenceId);
            return (clampedGb / driveEnduranceGb) * thermalMult * effectiveWearMult * variance;
        }

        private static bool IsArrayReachableInGroup(MsrNetworkBucket net, string expectedGroup, long storageRefId, out MsrStorageArrayState arr)
        {
            arr = null;
            if (net == null || storageRefId == 0L || string.IsNullOrEmpty(expectedGroup)) return false;
            MsrStorageArrayState candidate = MsrHypervisorContext.GetStorageArrayState(storageRefId);
            if (candidate == null || !candidate.IsOnlineThisTick)
                return false;
            if (candidate.HasActiveBucketStamp)
            {
                if (candidate.ActiveScopeId == net.ScopeId &&
                    string.Equals(candidate.ActiveGroupName, expectedGroup, StringComparison.OrdinalIgnoreCase))
                {
                    arr = candidate;
                    return true;
                }
                return false;
            }
            if (!net.StorageByGroup.TryGetValue(expectedGroup, out var list) || list == null) return false;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != null && list[i].HostRefId == storageRefId)
                {
                    arr = candidate;
                    return true;
                }
            }
            return false;
        }

        private static readonly float[] _wearWriteWeightsScratch = new float[MsrStoragePlacementMath.MaxPoolStripeWidth];

        /// <summary>
        /// Zero-GC write wear routing for a contract's hosted LUN extents using OpenZFS headroom-bounded free-space
        /// write weights (matching live write routing so wear, HA sync writes, and ZFS replication deltas land on
        /// the exact shelves absorbing new writes!).
        /// </summary>
        public static void RecordContractWrittenGb(MsrActiveContract c, MsrNetworkBucket net, float writtenGb, float dt = 0.5f)
        {
            if (c == null || net == null || writtenGb <= 0f || c.VolumeExtents == null || c.VolumeExtents.Count == 0)
                return;
            int active = MsrStorageVolumeReconciler.ComputeContractWriteWeightsForExtents(c, net, _wearWriteWeightsScratch);
            float appendRatio = MsrWorkloadDirector.GetPathAppendRatio(c.Path, c.WorkloadPhase);
            RecordExtentListWrittenGb(
                c.VolumeExtents, net, c.GroupName, writtenGb, c.TotalLiveStorageTb * 1024f, dt,
                appendRatio: appendRatio,
                overrideWeights: active > 0 ? _wearWriteWeightsScratch : null);
        }

        public static void RecordExtentListWrittenGb(
            List<MsrVolumeExtent> extents, MsrNetworkBucket net, string expectedGroup, float writtenGb,
            float totalLiveGb = 0f, float dt = 0.5f, float appendRatio = 0.50f, float[] overrideWeights = null)
        {
            if (extents == null || net == null || writtenGb <= 0f || extents.Count == 0) return;
            bool wearEnabled = GetEffectiveWearMultiplier() > 0f;

            for (int i = 0; i < extents.Count; i++)
            {
                MsrVolumeExtent ext = extents[i];
                if (ext.NeedsResync) continue;
                if (!IsArrayReachableInGroup(net, expectedGroup, ext.StorageRefId, out MsrStorageArrayState srcArr))
                    continue;
                if (srcArr.Health == MsrArrayHealth.Offline) continue;

                float writeWeight = overrideWeights != null && i < overrideWeights.Length
                    ? overrideWeights[i]
                    : ext.ShareWeight;
                float shareGb = writtenGb * writeWeight;
                if (shareGb <= 0f) continue;

                // Stage 2 ZFS Replication: accumulate pre-RAID logical dirty delta scaled by workload AppendRatio
                MsrStorageReplicationService.RecordLogicalPoolWriteGb(net.ScopeId, expectedGroup, srcArr.PoolName, shareGb, appendRatio);

                // Stage 3 Multi-Host HA: synchronous 2x/3x replica writes + dirty tracking + East-West cross-rack LAN
                if (ext.HasAnyReplica)
                    MsrStorageHaHealService.RouteReplicaWritesAndDirtyTracking(ext, net, expectedGroup, shareGb, totalLiveGb * ext.ShareWeight, dt);

                if (!wearEnabled) continue;

                if (ext.IsMoving && !ext.IsIntraServerBayMove &&
                    IsArrayReachableInGroup(net, expectedGroup, ext.MovingToStorageRefId, out MsrStorageArrayState dstArr) &&
                    dstArr.Health != MsrArrayHealth.Offline)
                {
                    // Mirror active live writes 50/50 during Storage vMotion cutover
                    MsrStorageTopologyMath.AccumulateWriteGb(srcArr, ext.BayMask, shareGb * 0.5f, allowWriteAmp: true);
                    MsrStorageTopologyMath.AccumulateWriteGb(dstArr, ext.MovingToBayMask, shareGb * 0.5f, allowWriteAmp: true);
                }
                else
                {
                    MsrStorageTopologyMath.AccumulateWriteGb(srcArr, ext.BayMask, shareGb, allowWriteAmp: true);
                }
            }
        }

        public static void RecordRdWrittenGb(long scopeId, string groupName, MsrNetworkBucket net, float writtenGb, float dt = 0.5f)
        {
            if (net == null || writtenGb <= 0f || string.IsNullOrEmpty(groupName)) return;
            // Always run RecordExtentListWrittenGb even when SSD wear is Off/Creative so Stage 2 replication deltas
            // and Stage 3 HA synchronous writes / dirty tracking still execute accurately!
            string scopedKey = MsrHypervisorContext.MakeScopedGroupKey(scopeId, groupName);
            if (string.IsNullOrEmpty(scopedKey)) return;
            if (MsrHypervisorContext.RdVolumeExtentsByGroup.TryGetValue(scopedKey, out var extents) && extents != null && extents.Count > 0)
            {
                float rdLiveGb = MsrResearchEngine.GetGroupRdStorageUsedTb(scopeId, groupName) * 1024f;
                RecordExtentListWrittenGb(extents, net, groupName, writtenGb, rdLiveGb, dt);
            }
        }

        /// <summary>
        /// Applies all accumulated per-bay write-only SAN Gigabytes directly onto healthy seated SSDs.
        /// Runs once every 5.0 s with zero heap allocations.
        /// </summary>
        public static void FlushAccumulatedWear(List<MsrNetworkBucket> buckets, float flushWindowSec = FlushIntervalSeconds)
        {
            float wearMult = GetEffectiveWearMultiplier();
            if (buckets == null || buckets.Count == 0)
                return;

            for (int b = 0; b < buckets.Count; b++)
            {
                MsrNetworkBucket net = buckets[b];
                if (net == null || net.StorageByGroup.Count == 0) continue;

                foreach (var kv in net.StorageByGroup)
                {
                    List<IMsrStorageHost> storList = kv.Value;
                    if (storList == null) continue;

                    for (int i = 0; i < storList.Count; i++)
                    {
                        if (!(storList[i] is MsrStorageServer srv) || srv.IsBeingDestroyed || srv.Slots == null)
                            continue;

                        MsrStorageArrayState arr = MsrHypervisorContext.GetStorageArrayState(srv.ReferenceId);
                        if (arr == null) continue;

                        if (wearMult <= 0f)
                        {
                            for (int s = 0; s < MsrStorageArrayState.BayCount; s++)
                            {
                                arr.LastFlushWriteGbByBay[s] = arr.PendingWriteGbByBay[s];
                                arr.PendingWriteGbByBay[s] = 0f;
                            }
                            continue;
                        }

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
                        bool anyThresholdChanged = false;

                        for (int s = 0; s < bayCount; s++)
                        {
                            float pendingGb = arr.PendingWriteGbByBay[s];
                            arr.LastFlushWriteGbByBay[s] = pendingGb;
                            arr.PendingWriteGbByBay[s] = 0f;
                            if (pendingGb <= 0.0001f) continue;

                            MsrBayRole role = arr.BayRoles[s];
                            if (role == MsrBayRole.HotSpare || role == MsrBayRole.Failed ||
                                role == MsrBayRole.EvictedFailed || role == MsrBayRole.Empty)
                                continue;

                            if (!(srv.Slots[s]?.Get() is MsrComponentItem drive) ||
                                drive.Kind != MsrComponentKind.Drive ||
                                drive.IsDriveFailed)
                                continue;

                            MsrDriveSpec spec = MsrHardwareSpecs.GetDrive(drive.Tier);
                            float bayMaxPhysicalGb = flushWindowSec > 0f ? (spec.ThroughputGbps * 1.55f * flushWindowSec) : pendingGb;
                            float clampedGb = Mathf.Min(pendingGb, bayMaxPhysicalGb);
                            float variance = MsrStorageArrayMath.ComputeDriveWearFactor(drive.ReferenceId);
                            float wearDelta = (clampedGb / spec.EnduranceGb) * thermalMult * wearMult * variance;
                            if (wearDelta <= 0f) continue;

                            MsrDriveHealthState prevState = drive.DriveHealthState;
                            drive.SmartHealth01 = Mathf.Max(0f, drive.SmartHealth01 - wearDelta);
                            drive.OnSmartHealthUpdated(rackOnline, srv);
                            if (drive.DriveHealthState != prevState)
                                anyThresholdChanged = true;
                        }

                        if (anyThresholdChanged)
                        {
                            MsrStorageArrayService.OnDriveHealthThresholdChanged(srv, rackOnline);
                        }
                    }
                }
            }
            MsrHypervisorContext.StorageWrittenGbByScopedGroup.Clear();
        }
    }
}
