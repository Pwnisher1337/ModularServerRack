using System;
using System.Collections.Generic;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Pure-C# RAID/ZFS topology previews, minimum spare tier rules, write amplification, and JBOD bay mask math.
    /// </summary>
    public static class MsrStorageTopologyMath
    {
        /// <summary>
        /// Computes the minimum SSD tier (1..4) required to replace logical slot <paramref name="logSlot"/>
        /// without shrinking the array's usable RAID capacity (RAID 5: min(slot, 2nd-largest);
        /// RAID 6: min(slot, 3rd-largest); RAID 10: min(slot, mirror-partner)). Zero-GC.
        /// </summary>
        public static byte GetRequiredSlotTier(
            MsrStorageArrayState arr,
            int logSlot,
            byte[] bayTiers,
            bool[] bayOccupied,
            bool[] bayHealthy)
        {
            if (arr == null || arr.Mode == MsrRaidMode.Jbod) return 1;
            int n = arr.MemberCount > 8 ? 8 : arr.MemberCount;
            if (n <= 0 || logSlot < 0 || logSlot >= n) return 1;

            byte ResolveNominalSlotTier(int idx)
            {
                sbyte b = arr.LogicalMemberBays[idx];
                if (b >= 0 && b < 8 &&
                    (arr.EvictedFailedBayMask & (1 << b)) == 0 &&
                    bayOccupied != null && bayHealthy != null && bayTiers != null &&
                    bayOccupied[b] && bayHealthy[b] && bayTiers[b] > 0)
                {
                    return bayTiers[b];
                }
                byte last = arr.LastKnownMemberTiers[idx];
                if (last > 0) return last;
                if (b >= 0 && b < 8 && bayTiers != null && bayTiers[b] > 0) return bayTiers[b];
                return 1;
            }

            byte slotTier = ResolveNominalSlotTier(logSlot);
            if (arr.Mode == MsrRaidMode.Raid10)
            {
                int partner = logSlot ^ 1;
                if (partner >= 0 && partner < n)
                {
                    byte pTier = ResolveNominalSlotTier(partner);
                    return slotTier < pTier ? slotTier : pTier;
                }
                return slotTier;
            }

            byte max1 = 0, max2 = 0, max3 = 0;
            for (int m = 0; m < n; m++)
            {
                byte t = ResolveNominalSlotTier(m);
                if (t >= max1) { max3 = max2; max2 = max1; max1 = t; }
                else if (t >= max2) { max3 = max2; max2 = t; }
                else if (t > max3) { max3 = t; }
            }

            byte capRef = arr.Mode == MsrRaidMode.Raid6 ? (max3 > 0 ? max3 : (byte)1) : (max2 > 0 ? max2 : (byte)1);
            return slotTier < capRef ? slotTier : capRef;
        }

        /// <summary>
        /// Minimum SSD tier (1..4) required for a standby Hot Spare so it can cover any logical slot
        /// in the array without reducing usable RAID capacity. Zero-GC.
        /// </summary>
        public static byte GetMinRequiredSpareTier(
            MsrStorageArrayState arr,
            byte[] bayTiers,
            bool[] bayOccupied,
            bool[] bayHealthy)
        {
            if (arr == null || arr.Mode == MsrRaidMode.Jbod) return 1;
            int n = arr.MemberCount > 8 ? 8 : arr.MemberCount;
            byte req = 1;
            for (int m = 0; m < n; m++)
            {
                byte slotReq = GetRequiredSlotTier(arr, m, bayTiers, bayOccupied, bayHealthy);
                if (slotReq > req) req = slotReq;
            }
            return req;
        }

        /// <summary>
        /// Pure-C# preview &amp; layout builder for switching or initializing <paramref name="newMode"/>.
        /// Shared by authoritative <c>TrySetArrayMode</c>, ImGui pre-validation, and <c>SimBench</c>.
        /// </summary>
        public static MsrRaidMode ResolveBestAchievableVdevMode(MsrRaidMode targetPoolMode, int healthyDriveCount)
        {
            if (healthyDriveCount <= 1 || targetPoolMode == MsrRaidMode.Jbod)
                return MsrRaidMode.Jbod;
            switch (targetPoolMode)
            {
                case MsrRaidMode.Raid6:
                    if (healthyDriveCount >= 4) return MsrRaidMode.Raid6;
                    if (healthyDriveCount == 3) return MsrRaidMode.Raid5;
                    return MsrRaidMode.Raid10; // 2 drives -> 1x2M protected mirror until 3rd/4th drive arrives
                case MsrRaidMode.Raid5:
                    if (healthyDriveCount >= 3) return MsrRaidMode.Raid5;
                    return MsrRaidMode.Raid10; // 2 drives -> 1x2M protected mirror until 3rd drive arrives
                case MsrRaidMode.Raid10:
                    return MsrRaidMode.Raid10; // >= 2 drives -> floor(N/2) mirror pairs
                default:
                    return MsrRaidMode.Jbod;
            }
        }

        public static bool TryPreviewSetArrayMode(
            MsrRaidMode currentMode,
            MsrRaidMode newMode,
            sbyte currentSpareBay,
            float liveUsedTb,
            float allocatedTb,
            int hostedVolumeCount,
            float thinRatio,
            byte[] bayTiers,
            bool[] bayOccupied,
            bool[] bayHealthy,
            out MsrStorageUnitArrayMirror previewMirror,
            out float projectedUsableTb,
            out string rejectReason,
            bool allowPoolOnlineReshape = false)
        {
            previewMirror = default;
            projectedUsableTb = 0f;
            rejectReason = string.Empty;

            int healthyCount = 0;
            for (int b = 0; b < 8; b++)
            {
                if (bayOccupied[b] && bayHealthy[b])
                    healthyCount++;
            }

            int minReq = MsrStorageArrayMath.GetMinLogicalMembers(newMode);
            if (healthyCount < minReq)
            {
                rejectReason = $"{MsrStorageArrayMath.FormatRaidModeShort(newMode)} requires at least {minReq} healthy SSDs (currently {healthyCount}).";
                return false;
            }

            int useMembers = healthyCount;
            if (newMode == MsrRaidMode.Raid10 && (useMembers & 1) != 0)
                useMembers--;

            sbyte keepSpare = -1;
            if (newMode != MsrRaidMode.Jbod && currentSpareBay >= 0 && currentSpareBay < 8 &&
                bayOccupied[currentSpareBay] && bayHealthy[currentSpareBay] &&
                healthyCount - 1 >= minReq)
            {
                keepSpare = currentSpareBay;
                useMembers = healthyCount - 1;
                if (newMode == MsrRaidMode.Raid10 && (useMembers & 1) != 0)
                    useMembers--;
            }

            int packedBays = 0;
            int packedTiers = 0;
            int filled = 0;
            for (int b = 0; b < 8; b++)
            {
                if (filled < useMembers && bayOccupied[b] && bayHealthy[b] && b != keepSpare)
                {
                    packedBays |= (b & 0xF) << (filled * 4);
                    packedTiers |= (bayTiers[b] & 0xF) << (filled * 4);
                    filled++;
                }
            }
            for (int rem = filled; rem < 8; rem++)
                packedBays |= 0xF << (rem * 4);

            // Ensure kept spare meets the new array's minimum spare tier; otherwise clear spare and re-enroll
            if (keepSpare >= 0 && bayTiers[keepSpare] < ComputeMinSpareTierFromPacked(newMode, filled, packedTiers))
            {
                keepSpare = -1;
                useMembers = healthyCount;
                if (newMode == MsrRaidMode.Raid10 && (useMembers & 1) != 0)
                    useMembers--;
                packedBays = 0;
                packedTiers = 0;
                filled = 0;
                for (int b = 0; b < 8; b++)
                {
                    if (filled < useMembers && bayOccupied[b] && bayHealthy[b])
                    {
                        packedBays |= (b & 0xF) << (filled * 4);
                        packedTiers |= (bayTiers[b] & 0xF) << (filled * 4);
                        filled++;
                    }
                }
                for (int rem = filled; rem < 8; rem++)
                    packedBays |= 0xF << (rem * 4);
            }

            previewMirror = new MsrStorageUnitArrayMirror
            {
                HasInitializedState = true,
                Mode = newMode,
                SpareBayIndex = keepSpare,
                MemberCount = (byte)filled,
                PackedLogicalBays = packedBays,
                PackedLastKnownTiers = packedTiers,
                RebuildingBayIndex = -1
            };

            MsrStorageArrayMath.ComputeCapacityFromMirror(
                in previewMirror,
                bayTiers[0], bayTiers[1], bayTiers[2], bayTiers[3],
                bayTiers[4], bayTiers[5], bayTiers[6], bayTiers[7],
                bayOccupied[0] && bayHealthy[0], bayOccupied[1] && bayHealthy[1],
                bayOccupied[2] && bayHealthy[2], bayOccupied[3] && bayHealthy[3],
                bayOccupied[4] && bayHealthy[4], bayOccupied[5] && bayHealthy[5],
                bayOccupied[6] && bayHealthy[6], bayOccupied[7] && bayHealthy[7],
                out projectedUsableTb, out _, out _, out _, out _);

            bool hasHostedVolumes = allocatedTb > 0.01f || hostedVolumeCount > 0;
            if (hasHostedVolumes)
            {
                if (!allowPoolOnlineReshape && (currentMode != MsrRaidMode.Jbod || newMode == MsrRaidMode.Jbod))
                {
                    rejectReason = $"Evacuate hosted volumes first before changing {MsrStorageArrayMath.FormatRaidModeShort(currentMode)} -> {MsrStorageArrayMath.FormatRaidModeShort(newMode)}.";
                    return false;
                }

                float effThin = thinRatio > 0.1f ? thinRatio : 1.0f;
                bool physOver = liveUsedTb > projectedUsableTb + 0.01f;
                bool virtOver = !allowPoolOnlineReshape && allocatedTb > projectedUsableTb * effThin + 0.05f;
                if (physOver || virtOver)
                {
                    rejectReason = $"Insufficient headroom for in-place {MsrStorageArrayMath.FormatRaidModeShort(newMode)}: need >= {liveUsedTb:F1} TB live (projected {projectedUsableTb:F0} TB usable).";
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Pure-C# validator &amp; online-shrink preview for assigning <paramref name="bayIdx"/> as a standby Hot Spare.
        /// Supports both unassigned bays AND releasing an active RAID member bay (or RAID 10 mirror pair) online
        /// when the array is Optimal, remaining members &gt;= minimum, spare tier &gt;= required tier, and usable TB covers hosted data.
        /// </summary>
        public static bool TryPreviewAssignHotSpare(
            MsrStorageArrayState arr,
            int bayIdx,
            float thinRatio,
            byte[] bayTiers,
            bool[] bayOccupied,
            bool[] bayHealthy,
            out MsrStorageUnitArrayMirror previewMirror,
            out float projectedUsableTb,
            out bool shrinksActiveMembers,
            out string rejectReason)
        {
            previewMirror = default;
            projectedUsableTb = arr != null ? arr.UsableTb : 0f;
            shrinksActiveMembers = false;
            rejectReason = string.Empty;

            if (arr == null || arr.Mode == MsrRaidMode.Jbod)
            {
                rejectReason = "Hot Spare requires RAIDZ1, RAIDZ2, or Mirrors.";
                return false;
            }
            if (bayIdx < 0 || bayIdx >= 8 || !bayOccupied[bayIdx] || !bayHealthy[bayIdx])
            {
                rejectReason = $"Bay {bayIdx + 1} does not contain a healthy SSD.";
                return false;
            }
            if ((arr.EvictedFailedBayMask & (1 << bayIdx)) != 0 || arr.RebuildingBayIndex == bayIdx)
            {
                rejectReason = $"Bay {bayIdx + 1} cannot be assigned as a Hot Spare right now.";
                return false;
            }

            int n = arr.MemberCount > 8 ? 8 : arr.MemberCount;
            int memberSlot = arr.GetLogicalMemberSlot(bayIdx);

            int packedBays = 0;
            int packedTiers = 0;
            int newCount = 0;

            if (memberSlot < 0)
            {
                // Unassigned / already-spare bay: keep current logical members intact
                byte reqTier = GetMinRequiredSpareTier(arr, bayTiers, bayOccupied, bayHealthy);
                if (bayTiers[bayIdx] < reqTier)
                {
                    rejectReason = $"Bay {bayIdx + 1} (T{bayTiers[bayIdx]} · {MsrStorageArrayMath.GetDriveCapacityTb(bayTiers[bayIdx]):F0} TB) is smaller than required array member tier (T{reqTier} · {MsrStorageArrayMath.GetDriveCapacityTb(reqTier):F0} TB).";
                    return false;
                }
                for (int m = 0; m < n; m++)
                {
                    sbyte mb = arr.LogicalMemberBays[m];
                    if (mb >= 0 && mb < 8)
                        packedBays |= (mb & 0xF) << (m * 4);
                    else
                        packedBays |= 0xF << (m * 4);
                    packedTiers |= (arr.LastKnownMemberTiers[m] & 0xF) << (m * 4);
                }
                for (int rem = n; rem < 8; rem++)
                    packedBays |= 0xF << (rem * 4);
                newCount = n;
            }
            else
            {
                // Online release of an active RAID member bay (or RAID 10 mirror pair) into standby HotSpare
                if (arr.Health != MsrArrayHealth.Optimal || arr.IsAnyRebuildActive || arr.ActiveLogicalFaults > 0)
                {
                    rejectReason = "Array must be Optimal (no active faults or rebuilds) to release an active member as Hot Spare.";
                    return false;
                }

                int minReq = MsrStorageArrayMath.GetMinLogicalMembers(arr.Mode);
                int dropStep = arr.Mode == MsrRaidMode.Raid10 ? 2 : 1;
                if (n - dropStep < minReq)
                {
                    rejectReason = $"{MsrStorageArrayMath.FormatRaidModeShort(arr.Mode)} requires at least {minReq} active members — cannot shrink {n}-drive array further.";
                    return false;
                }

                int dropPartnerSlot = arr.Mode == MsrRaidMode.Raid10 ? (memberSlot ^ 1) : -1;
                for (int m = 0; m < n; m++)
                {
                    if (m == memberSlot || m == dropPartnerSlot) continue;
                    sbyte mb = arr.LogicalMemberBays[m];
                    byte mt = (mb >= 0 && mb < 8 && bayOccupied[mb] && bayHealthy[mb] && bayTiers[mb] > 0)
                        ? bayTiers[mb]
                        : arr.LastKnownMemberTiers[m];
                    if (mb >= 0 && mb < 8)
                        packedBays |= (mb & 0xF) << (newCount * 4);
                    else
                        packedBays |= 0xF << (newCount * 4);
                    packedTiers |= (mt & 0xF) << (newCount * 4);
                    newCount++;
                }
                for (int rem = newCount; rem < 8; rem++)
                    packedBays |= 0xF << (rem * 4);

                // Validate spare tier against the shrunk logical layout
                byte reqTier = ComputeMinSpareTierFromPacked(arr.Mode, newCount, packedTiers);
                if (bayTiers[bayIdx] < reqTier)
                {
                    rejectReason = $"Bay {bayIdx + 1} (T{bayTiers[bayIdx]} · {MsrStorageArrayMath.GetDriveCapacityTb(bayTiers[bayIdx]):F0} TB) is smaller than required array member tier (T{reqTier} · {MsrStorageArrayMath.GetDriveCapacityTb(reqTier):F0} TB).";
                    return false;
                }

                shrinksActiveMembers = true;
            }

            previewMirror = new MsrStorageUnitArrayMirror
            {
                HasInitializedState = true,
                Mode = arr.Mode,
                SpareBayIndex = (sbyte)bayIdx,
                EvictedFailedBayMask = arr.EvictedFailedBayMask,
                MemberCount = (byte)newCount,
                PackedLogicalBays = packedBays,
                PackedLastKnownTiers = packedTiers,
                RebuildingBayIndex = arr.RebuildingBayIndex
            };

            MsrStorageArrayMath.ComputeCapacityFromMirror(
                in previewMirror,
                bayTiers[0], bayTiers[1], bayTiers[2], bayTiers[3],
                bayTiers[4], bayTiers[5], bayTiers[6], bayTiers[7],
                bayOccupied[0] && bayHealthy[0], bayOccupied[1] && bayHealthy[1],
                bayOccupied[2] && bayHealthy[2], bayOccupied[3] && bayHealthy[3],
                bayOccupied[4] && bayHealthy[4], bayOccupied[5] && bayHealthy[5],
                bayOccupied[6] && bayHealthy[6], bayOccupied[7] && bayHealthy[7],
                out projectedUsableTb, out _, out _, out _, out _);

            if (shrinksActiveMembers && (arr.AllocatedTb > 0.01f || arr.HostedVolumeCount > 0 || arr.LiveUsedTb > 0.01f || arr.PendingIncomingLiveTb > 0.01f))
            {
                float effThin = thinRatio > 0.1f ? thinRatio : 1.0f;
                float projLive = arr.LiveUsedTb + arr.PendingIncomingLiveTb;
                if (projLive > projectedUsableTb + 0.01f || arr.AllocatedTb > projectedUsableTb * effThin + 0.05f)
                {
                    rejectReason = $"Cannot shrink to {newCount} members for Hot Spare: hosted data ({projLive:F1} TB live / {(arr.AllocatedTb / effThin):F1} TB req) exceeds {projectedUsableTb:F0} TB usable.";
                    return false;
                }
            }

            return true;
        }

        private static byte ComputeMinSpareTierFromPacked(MsrRaidMode mode, int count, int packedTiers)
        {
            if (mode == MsrRaidMode.Jbod || count <= 0) return 1;
            if (mode == MsrRaidMode.Raid10)
            {
                byte req = 1;
                for (int p = 0; p + 1 < count; p += 2)
                {
                    byte t0 = MsrStorageArrayMath.UnpackUnsignedNibble(packedTiers, p);
                    byte t1 = MsrStorageArrayMath.UnpackUnsignedNibble(packedTiers, p + 1);
                    byte pairReq = t0 < t1 ? t0 : t1;
                    if (pairReq > req) req = pairReq;
                }
                return req;
            }

            byte max1 = 0, max2 = 0, max3 = 0;
            for (int m = 0; m < count; m++)
            {
                byte t = MsrStorageArrayMath.UnpackUnsignedNibble(packedTiers, m);
                if (t == 0) t = 1;
                if (t >= max1) { max3 = max2; max2 = max1; max1 = t; }
                else if (t >= max2) { max3 = max2; max2 = t; }
                else if (t > max3) { max3 = t; }
            }
            byte capRef = mode == MsrRaidMode.Raid6 ? (max3 > 0 ? max3 : (byte)1) : (max2 > 0 ? max2 : (byte)1);
            byte best = 1;
            for (int m = 0; m < count; m++)
            {
                byte t = MsrStorageArrayMath.UnpackUnsignedNibble(packedTiers, m);
                if (t == 0) t = 1;
                byte slotReq = t < capRef ? t : capRef;
                if (slotReq > best) best = slotReq;
            }
            return best;
        }

        /// <summary>
        /// Zero-GC write wear router accumulating logical write GB into arr.PendingWriteGbByBay[0..7]
        /// with exact RAID write amplification (JBOD 1.0x, RAID 5 1.30x, RAID 6 1.50x, RAID 10 2.00x)
        /// and degraded write stress multiplier (RAID 5 1.25x, RAID 6 1.15x/1.35x, RAID 10 1.15x).
        /// For JBOD, strictly scopes writes to healthy bays marked in <paramref name="bayMask"/>.
        /// For RAID, writes stripe evenly across healthy active members in LogicalMemberBays (never HotSpare or EvictedFailed).
        /// </summary>
        public static void AccumulateWriteGb(MsrStorageArrayState arr, byte bayMask, float logicalWriteGb, bool allowWriteAmp = true)
        {
            if (arr == null || logicalWriteGb <= 0f) return;

            float degMult = allowWriteAmp ? MsrStorageArrayMath.GetDegradedWearMultiplier(arr.Mode, arr.ActiveLogicalFaults) : 1.0f;
            float totalPhysicalGb = logicalWriteGb * (allowWriteAmp ? MsrStorageArrayMath.GetWriteAmplification(arr.Mode) : 1.0f) * degMult;
            float totalIo = 0f;

            if (arr.Mode == MsrRaidMode.Jbod)
            {
                for (int b = 0; b < 8; b++)
                {
                    if ((bayMask & (1 << b)) == 0) continue;
                    if (!MsrStorageArrayMath.IsActiveMemberRole(arr.BayRoles[b])) continue;
                    totalIo += MsrStorageArrayMath.GetDriveThroughputGbps(arr.LastBayTier[b]);
                }
                if (totalIo <= 0.0001f) return;
                for (int b = 0; b < 8; b++)
                {
                    if ((bayMask & (1 << b)) == 0) continue;
                    if (!MsrStorageArrayMath.IsActiveMemberRole(arr.BayRoles[b])) continue;
                    float bayIo = MsrStorageArrayMath.GetDriveThroughputGbps(arr.LastBayTier[b]);
                    arr.PendingWriteGbByBay[b] += totalPhysicalGb * (bayIo / totalIo);
                }
                return;
            }

            // RAID 5/6/10: distribute across all healthy active logical members (including Parity/Mirror!)
            int healthyCount = 0;
            for (int b = 0; b < 8; b++)
            {
                if (!arr.IsPhysicalBayInLogicalMembers(b)) continue;
                MsrBayRole role = arr.BayRoles[b];
                if (MsrStorageArrayMath.IsActiveMemberRole(role) || (arr.IsParityInitRebuild && role == MsrBayRole.Rebuilding))
                {
                    totalIo += MsrStorageArrayMath.GetDriveThroughputGbps(arr.LastBayTier[b]);
                    healthyCount++;
                }
            }
            if (healthyCount == 0 || totalIo <= 0.0001f) return;

            for (int b = 0; b < 8; b++)
            {
                if (!arr.IsPhysicalBayInLogicalMembers(b)) continue;
                MsrBayRole role = arr.BayRoles[b];
                if (MsrStorageArrayMath.IsActiveMemberRole(role) || (arr.IsParityInitRebuild && role == MsrBayRole.Rebuilding))
                {
                    float bayIo = MsrStorageArrayMath.GetDriveThroughputGbps(arr.LastBayTier[b]);
                    arr.PendingWriteGbByBay[b] += totalPhysicalGb * (bayIo / totalIo);
                }
            }
        }

        public static float GetJbodMaskCapacityTb(MsrStorageArrayState arr, byte bayMask)
        {
            if (arr == null) return 0f;
            float sum = 0f;
            for (int b = 0; b < 8; b++)
            {
                if ((bayMask & (1 << b)) != 0 && MsrStorageArrayMath.IsActiveMemberRole(arr.BayRoles[b]))
                    sum += MsrStorageArrayMath.GetDriveCapacityTb(arr.LastBayTier[b]);
            }
            return sum;
        }

        public static float GetJbodMaskThroughputGbps(MsrStorageArrayState arr, byte bayMask)
        {
            if (arr == null) return 0f;
            float sum = 0f;
            for (int b = 0; b < 8; b++)
            {
                if ((bayMask & (1 << b)) != 0 && MsrStorageArrayMath.IsActiveMemberRole(arr.BayRoles[b]))
                    sum += MsrStorageArrayMath.GetDriveThroughputGbps(arr.LastBayTier[b]);
            }
            return sum;
        }

        public static byte GetActiveMemberBayMask(MsrStorageArrayState arr)
        {
            if (arr == null) return 0;
            byte mask = 0;
            for (int b = 0; b < 8; b++)
            {
                if (MsrStorageArrayMath.IsActiveMemberRole(arr.BayRoles[b]))
                    mask |= (byte)(1 << b);
            }
            return mask;
        }

        /// <summary>
        /// Widens a JBOD extent's BayMask in-place so the masked healthy data bays satisfy both the R&amp;D
        /// 85% physical scratch ceiling and live SAN I/O throughput share without overloading Bay 1. Zero-GC.
        /// </summary>
        public static byte WidenJbodBayMaskForRd(MsrStorageArrayState arr, byte currentMask, float reqLiveTb, float reqIoGbps)
        {
            if (arr == null) return 0;
            byte activeMask = GetActiveMemberBayMask(arr);
            if (activeMask == 0) return currentMask;

            byte mask = (byte)(currentMask & activeMask);
            if (mask == 0)
            {
                int seedBay = -1;
                float bestSeedScore = float.MinValue;
                for (int b = 0; b < 8; b++)
                {
                    if ((activeMask & (1 << b)) == 0 || !MsrStorageArrayMath.IsActiveMemberRole(arr.BayRoles[b])) continue;
                    float freePhys = Math.Max(0f, MsrStorageArrayMath.GetDriveCapacityTb(arr.LastBayTier[b]) - arr.JbodBayLiveUsedTb[b]);
                    float score = freePhys * 10f + arr.LastBaySmartPct[b] * 0.01f;
                    if (score > bestSeedScore)
                    {
                        bestSeedScore = score;
                        seedBay = b;
                    }
                }
                if (seedBay >= 0)
                    mask = (byte)(1 << seedBay);
            }

            float maskCap = GetJbodMaskCapacityTb(arr, mask);
            float maskIo = GetJbodMaskThroughputGbps(arr, mask);
            while (reqLiveTb > maskCap * 0.85f + 0.02f || reqIoGbps > maskIo + 0.10f)
            {
                int bestBay = -1;
                float bestScore = float.MinValue;
                for (int b = 0; b < 8; b++)
                {
                    if ((mask & (1 << b)) != 0) continue;
                    if ((activeMask & (1 << b)) == 0 || !MsrStorageArrayMath.IsActiveMemberRole(arr.BayRoles[b])) continue;
                    float bayCap = MsrStorageArrayMath.GetDriveCapacityTb(arr.LastBayTier[b]);
                    float freePhys = Math.Max(0f, bayCap - arr.JbodBayLiveUsedTb[b]);
                    float score = freePhys * 10f + MsrStorageArrayMath.GetDriveThroughputGbps(arr.LastBayTier[b]) + arr.LastBaySmartPct[b] * 0.01f;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestBay = b;
                    }
                }
                if (bestBay < 0) break;
                mask |= (byte)(1 << bestBay);
                maskCap += MsrStorageArrayMath.GetDriveCapacityTb(arr.LastBayTier[bestBay]);
                maskIo += MsrStorageArrayMath.GetDriveThroughputGbps(arr.LastBayTier[bestBay]);
            }

            return mask;
        }
    }
}
