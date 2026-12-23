using System;
using System.Collections.Generic;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Pure-C# multi-server striping, R&amp;D extent distribution, live spillover, and zpool placement policy math.
    /// </summary>
    public static class MsrStoragePlacementMath
    {
        private static MsrStorageArrayState FindArrayByRefId(List<MsrStorageArrayState> arrays, long storageRefId)
        {
            if (arrays == null || storageRefId == 0L) return null;
            for (int i = 0; i < arrays.Count; i++)
            {
                MsrStorageArrayState a = arrays[i];
                if (a != null && a.StorageRefId == storageRefId)
                    return a;
            }
            return null;
        }

        private static bool ContainsExtentRefId(List<MsrVolumeExtent> extents, long storageRefId)
        {
            for (int i = 0; i < extents.Count; i++)
            {
                if (extents[i].StorageRefId == storageRefId)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Proportionally binds a multi-server volume across healthy candidate arrays so no single array is
        /// greedily packed to 100% SAN FULL while sibling servers still have free headroom. Zero-GC steady state.
        /// </summary>
        public static bool BindProportionalMultiServerStripe(
            List<MsrVolumeExtent> dst,
            List<MsrStorageArrayState> candidates,
            float needTb,
            float liveTb,
            float effThin)
        {
            if (dst == null) return false;
            dst.Clear();
            if (candidates == null || candidates.Count == 0) return false;

            float reqVirt = Math.Max(0.1f, needTb);
            float reqPhysSafe = liveTb > 0.01f ? (liveTb / 0.88f) : 0f;
            float sumVirt = 0f;
            float sumPhys = 0f;

            for (int pass = 0; pass < candidates.Count; pass++)
            {
                if (dst.Count > 0 && sumVirt >= reqVirt - 0.01f && sumPhys >= reqPhysSafe - 0.01f)
                    break;

                MsrStorageArrayState pick = null;
                float bestMetric = 0f;
                for (int i = 0; i < candidates.Count; i++)
                {
                    MsrStorageArrayState cand = candidates[i];
                    if (cand == null || cand.Health == MsrArrayHealth.Offline || cand.Health == MsrArrayHealth.Empty || cand.UsableTb <= 0.01f)
                        continue;
                    if (ContainsExtentRefId(dst, cand.StorageRefId))
                        continue;

                    float freeVirt = Math.Max(0f, cand.UsableTb * effThin - cand.AllocatedTb);
                    float freePhys = Math.Max(0f, cand.UsableTb - (cand.LiveUsedTb + cand.PendingIncomingLiveTb));
                    float metric = liveTb > 0.01f ? Math.Min(freeVirt, freePhys * effThin) : freeVirt;
                    if (metric > bestMetric)
                    {
                        bestMetric = metric;
                        pick = cand;
                    }
                }
                if (pick == null) break;

                sumVirt += Math.Max(0f, pick.UsableTb * effThin - pick.AllocatedTb);
                sumPhys += Math.Max(0f, pick.UsableTb - (pick.LiveUsedTb + pick.PendingIncomingLiveTb));
                dst.Add(new MsrVolumeExtent
                {
                    StorageRefId = pick.StorageRefId,
                    BayMask = pick.Mode == MsrRaidMode.Jbod ? MsrStorageTopologyMath.WidenJbodBayMaskForRd(pick, 0, 0.5f, 0f) : (byte)0xFF,
                    ShareWeight = 1.0f
                });
            }

            if (dst.Count == 0) return false;

            float weightDenom = 0f;
            bool weightByPhys = liveTb >= reqVirt * 0.50f || effThin <= 1.01f;
            for (int i = 0; i < dst.Count; i++)
            {
                MsrStorageArrayState arr = FindArrayByRefId(candidates, dst[i].StorageRefId);
                float cap = arr == null
                    ? 0.05f
                    : Math.Max(0.05f, weightByPhys ? (arr.UsableTb - (arr.LiveUsedTb + arr.PendingIncomingLiveTb)) : (arr.UsableTb * effThin - arr.AllocatedTb));
                dst[i].ShareWeight = cap;
                weightDenom += cap;
            }
            if (weightDenom > 0.0001f)
            {
                float inv = 1.0f / weightDenom;
                for (int i = 0; i < dst.Count; i++)
                    dst[i].ShareWeight *= inv;
            }
            return true;
        }

        /// <summary>
        /// Dynamically scales, rebalances, and bay-widens R&amp;D Lab scratch volume extents (RVOL) across online
        /// healthy arrays in an R&amp;D Lab cluster. In <see cref="MsrPlacementPolicy.Balanced"/> mode, stripes across
        /// all non-evacuated healthy servers in the pool for maximum parallel GB/s and uniform wear; in
        /// <see cref="MsrPlacementPolicy.Consolidated"/> mode, recruits only as many servers as needed to stay within
        /// the 70% zero-queue-delay I/O envelope and 85% physical TB ceiling so unused servers enter NVMe Standby (-50% W).
        /// Zero-GC in steady state.
        /// </summary>
        public static void ReconcileRdExtentDistribution(
            List<MsrVolumeExtent> extents,
            List<MsrStorageArrayState> onlineGroupArrays,
            HashSet<long> evacuatedRefIds,
            float rdUsedTb,
            float desiredIoGbps,
            MsrPlacementPolicy poolPolicy = MsrPlacementPolicy.Consolidated)
        {
            if (extents == null || rdUsedTb <= 0.01f || onlineGroupArrays == null || onlineGroupArrays.Count == 0)
                return;

            // Prune any bound extent whose array became Empty/Offline (0 usable TB)
            bool anyPruned = false;
            for (int i = extents.Count - 1; i >= 0; i--)
            {
                MsrStorageArrayState arr = FindArrayByRefId(onlineGroupArrays, extents[i].StorageRefId);
                if (arr != null && (arr.Health == MsrArrayHealth.Offline || arr.Health == MsrArrayHealth.Empty || arr.UsableTb <= 0.01f))
                {
                    extents.RemoveAt(i);
                    anyPruned = true;
                }
            }

            // Count non-evacuated healthy arrays available for Balanced wide striping
            int nonEvacHealthyCount = 0;
            for (int i = 0; i < onlineGroupArrays.Count; i++)
            {
                MsrStorageArrayState cand = onlineGroupArrays[i];
                if (cand == null || cand.Health == MsrArrayHealth.Offline || cand.Health == MsrArrayHealth.Empty || cand.UsableTb <= 0.01f)
                    continue;
                if (evacuatedRefIds != null && evacuatedRefIds.Contains(cand.StorageRefId))
                    continue;
                if ((cand.UsableTb - cand.LiveUsedTb) > 0.05f)
                    nonEvacHealthyCount++;
            }

            float safeIoKnee = poolPolicy == MsrPlacementPolicy.Consolidated ? MsrStorageArrayMath.SafeConsolidateIoFrac : 0.75f;

            // Measure current bound subset capacity (85% ceiling) & SAN I/O zero-lag comfort ceiling
            float sumBoundSafeTb = 0f;
            float sumBoundPhysTb = 0f;
            float sumBoundIoGbps = 0f;
            float sumBoundSafeIoGbps = 0f;
            bool anySingleOverSafe = false;
            for (int i = 0; i < extents.Count; i++)
            {
                MsrStorageArrayState arr = FindArrayByRefId(onlineGroupArrays, extents[i].StorageRefId);
                if (arr == null) continue;
                float freePhys = Math.Max(0f, arr.UsableTb - arr.LiveUsedTb);
                sumBoundPhysTb += freePhys;
                sumBoundSafeTb += freePhys * 0.85f;
                sumBoundIoGbps += arr.EffectiveIoGbps;
                sumBoundSafeIoGbps += arr.EffectiveIoGbps * safeIoKnee;

                float extTb = rdUsedTb * extents[i].ShareWeight;
                float extIo = desiredIoGbps * extents[i].ShareWeight;
                if (extTb > freePhys * 0.88f + 0.05f || (desiredIoGbps > 0.5f && extIo > arr.EffectiveIoGbps * (safeIoKnee + 0.03f) + 0.08f))
                    anySingleOverSafe = true;
            }

            bool needMoreCap = rdUsedTb > sumBoundSafeTb + 0.10f;
            bool needMoreIo = desiredIoGbps > sumBoundSafeIoGbps + 0.10f;
            bool wantWideBalanced = poolPolicy == MsrPlacementPolicy.Balanced && extents.Count < nonEvacHealthyCount;
            bool needsRecruitment = extents.Count == 0 || anyPruned || anySingleOverSafe || needMoreCap || needMoreIo || wantWideBalanced;

            if (needsRecruitment)
            {
                // 1. Recruit non-evacuated online healthy arrays (all of them in Balanced; minimum zero-lag subset in Consolidated)
                for (int pass = 0; pass < onlineGroupArrays.Count; pass++)
                {
                    if (poolPolicy != MsrPlacementPolicy.Balanced &&
                        extents.Count > 0 &&
                        sumBoundSafeTb >= rdUsedTb - 0.05f &&
                        sumBoundSafeIoGbps >= desiredIoGbps - 0.05f)
                    {
                        break;
                    }

                    MsrStorageArrayState best = null;
                    float bestScore = float.MinValue;
                    for (int i = 0; i < onlineGroupArrays.Count; i++)
                    {
                        MsrStorageArrayState cand = onlineGroupArrays[i];
                        if (cand == null || cand.Health == MsrArrayHealth.Offline || cand.Health == MsrArrayHealth.Empty || cand.UsableTb <= 0.01f)
                            continue;
                        if (evacuatedRefIds != null && evacuatedRefIds.Contains(cand.StorageRefId))
                            continue;
                        if (ContainsExtentRefId(extents, cand.StorageRefId))
                            continue;

                        float freePhys = Math.Max(0f, cand.UsableTb - cand.LiveUsedTb);
                        if (freePhys <= 0.05f) continue;

                        float score = freePhys * 0.5f + cand.EffectiveIoGbps * 1.5f;
                        if (cand.Mode == MsrRaidMode.Jbod) score += 40f;
                        if (cand.Health == MsrArrayHealth.Optimal) score += 25f;
                        if (score > bestScore)
                        {
                            bestScore = score;
                            best = cand;
                        }
                    }
                    if (best == null) break;

                    float addPhys = Math.Max(0f, best.UsableTb - best.LiveUsedTb);
                    sumBoundPhysTb += addPhys;
                    sumBoundSafeTb += addPhys * 0.85f;
                    sumBoundIoGbps += best.EffectiveIoGbps;
                    sumBoundSafeIoGbps += best.EffectiveIoGbps * safeIoKnee;
                    extents.Add(new MsrVolumeExtent
                    {
                        StorageRefId = best.StorageRefId,
                        BayMask = best.Mode == MsrRaidMode.Jbod ? (byte)0 : (byte)0xFF,
                        ShareWeight = 1.0f
                    });
                }

                // 2. Safety valve: only override evacuated servers if remaining arrays physically cannot hold rdUsedTb (preventing SAN FULL)
                if (evacuatedRefIds != null && evacuatedRefIds.Count > 0 && sumBoundPhysTb < rdUsedTb + 0.25f)
                {
                    for (int pass = 0; pass < onlineGroupArrays.Count && sumBoundPhysTb < rdUsedTb + 0.25f; pass++)
                    {
                        MsrStorageArrayState bestEvac = null;
                        float bestPhys = 0.05f;
                        for (int i = 0; i < onlineGroupArrays.Count; i++)
                        {
                            MsrStorageArrayState cand = onlineGroupArrays[i];
                            if (cand == null || cand.Health == MsrArrayHealth.Offline || cand.Health == MsrArrayHealth.Empty || cand.UsableTb <= 0.01f)
                                continue;
                            if (ContainsExtentRefId(extents, cand.StorageRefId))
                                continue;
                            float freePhys = Math.Max(0f, cand.UsableTb - cand.LiveUsedTb);
                            if (freePhys > bestPhys)
                            {
                                bestPhys = freePhys;
                                bestEvac = cand;
                            }
                        }
                        if (bestEvac == null) break;

                        evacuatedRefIds.Remove(bestEvac.StorageRefId);
                        sumBoundPhysTb += bestPhys;
                        sumBoundSafeTb += bestPhys * 0.85f;
                        sumBoundIoGbps += bestEvac.EffectiveIoGbps;
                        sumBoundSafeIoGbps += bestEvac.EffectiveIoGbps * 0.75f;
                        extents.Add(new MsrVolumeExtent
                        {
                            StorageRefId = bestEvac.StorageRefId,
                            BayMask = bestEvac.Mode == MsrRaidMode.Jbod ? (byte)0 : (byte)0xFF,
                            ShareWeight = 1.0f
                        });
                    }
                }
            }

            // 3. Always refresh ShareWeight in-place (zero allocations!) so in-place JBOD -> RAID conversions,
            //    Hot Spare changes, or rebuild I/O reductions immediately balance I/O and physical capacity.
            if (extents.Count == 1)
            {
                extents[0].ShareWeight = 1.0f;
            }
            else if (extents.Count > 1)
            {
                bool balanceByIo = desiredIoGbps > 0.5f && sumBoundIoGbps > 0.05f && sumBoundSafeTb >= rdUsedTb - 0.05f;
                float weightSum = 0f;
                for (int i = 0; i < extents.Count; i++)
                {
                    MsrStorageArrayState arr = FindArrayByRefId(onlineGroupArrays, extents[i].StorageRefId);
                    float w = arr == null
                        ? 0.05f
                        : Math.Max(0.05f, balanceByIo ? arr.EffectiveIoGbps : (arr.UsableTb - arr.LiveUsedTb));
                    extents[i].ShareWeight = w;
                    weightSum += w;
                }
                if (weightSum > 0.0001f)
                {
                    float inv = 1.0f / weightSum;
                    for (int i = 0; i < extents.Count; i++)
                        extents[i].ShareWeight *= inv;
                }

                // Clamp any I/O-weighted share that would exceed an array's 86% physical capacity ceiling
                if (balanceByIo && rdUsedTb > 0.1f)
                {
                    float excess = 0f;
                    float slackSum = 0f;
                    for (int i = 0; i < extents.Count; i++)
                    {
                        MsrStorageArrayState arr = FindArrayByRefId(onlineGroupArrays, extents[i].StorageRefId);
                        float freePhys = arr != null ? Math.Max(0.05f, arr.UsableTb - arr.LiveUsedTb) : 0.05f;
                        float maxW = (freePhys * 0.86f) / rdUsedTb;
                        if (extents[i].ShareWeight > maxW)
                        {
                            excess += extents[i].ShareWeight - maxW;
                            extents[i].ShareWeight = maxW;
                        }
                        else
                        {
                            slackSum += maxW - extents[i].ShareWeight;
                        }
                    }
                    if (excess > 0.0001f && slackSum > 0.0001f)
                    {
                        for (int i = 0; i < extents.Count; i++)
                        {
                            MsrStorageArrayState arr = FindArrayByRefId(onlineGroupArrays, extents[i].StorageRefId);
                            float freePhys = arr != null ? Math.Max(0.05f, arr.UsableTb - arr.LiveUsedTb) : 0.05f;
                            float maxW = (freePhys * 0.86f) / rdUsedTb;
                            float slack = maxW - extents[i].ShareWeight;
                            if (slack > 0f)
                                extents[i].ShareWeight += Math.Min(slack, excess * (slack / slackSum));
                        }
                    }
                }
            }

            // 4. Size per-extent BayMask (widen JBOD bays smoothly for both TB and live SAN I/O share)
            for (int i = 0; i < extents.Count; i++)
            {
                MsrVolumeExtent ext = extents[i];
                if (ext.IsMoving) continue;
                MsrStorageArrayState arr = FindArrayByRefId(onlineGroupArrays, ext.StorageRefId);
                if (arr == null) continue;

                if (arr.Mode != MsrRaidMode.Jbod)
                {
                    ext.BayMask = 0xFF;
                }
                else
                {
                    ext.BayMask = MsrStorageTopologyMath.WidenJbodBayMaskForRd(
                        arr,
                        ext.BayMask,
                        rdUsedTb * ext.ShareWeight,
                        desiredIoGbps * ext.ShareWeight);
                }
            }
        }

        /// <summary>
        /// Computes true striped transfer throughput across multi-server volume extents:
        /// min(arr_i.EffectiveIoGbps / ShareWeight_i) across online reachable extents. Zero-GC.
        /// </summary>
        public static float ComputeExtentWeightedIoCeiling(float arrayEffectiveIoGbps, float shareWeight)
        {
            if (arrayEffectiveIoGbps <= 0.001f) return 0f;
            float w = shareWeight > 0.05f ? shareWeight : 0.05f;
            return arrayEffectiveIoGbps / w;
        }

        /// <summary>
        /// Selects healthy JBOD bays (excluding <paramref name="excludeMask"/>) that satisfy BOTH virtual thin
        /// quota (<paramref name="needAllocTb"/>) AND 1:1 physical live headroom (<paramref name="needLiveTb"/>),
        /// preventing 2:1/3:1 thin-provisioned JBOD bay evacuations from overfilling a target SSD past 100% physical capacity.
        /// Returns 0 if sibling bays lack sufficient physical capacity. Zero-GC.
        /// </summary>
        public static byte SelectJbodBayMaskPhysicalSafe(
            MsrStorageArrayState arr,
            float needAllocTb,
            float needLiveTb,
            float effThin,
            byte excludeMask,
            out float gatheredFreePhysTb)
        {
            gatheredFreePhysTb = 0f;
            if (arr == null) return 0;

            float reqAlloc = Math.Max(0.05f, needAllocTb);
            float reqLive = Math.Max(0.05f, needLiveTb);
            byte mask = 0;
            float sumVirt = 0f;

            while (sumVirt < reqAlloc - 0.01f || gatheredFreePhysTb < reqLive - 0.01f)
            {
                int bestBay = -1;
                float bestScore = 0f;
                for (int b = 0; b < 8; b++)
                {
                    byte bit = (byte)(1 << b);
                    if ((excludeMask & bit) != 0 || (mask & bit) != 0) continue;
                    if (!MsrStorageArrayMath.IsActiveMemberRole(arr.BayRoles[b])) continue;

                    float bayCap = MsrStorageArrayMath.GetDriveCapacityTb(arr.LastBayTier[b]);
                    float freeVirt = Math.Max(0f, bayCap * effThin - arr.JbodBayAllocatedTb[b]);
                    float freePhys = Math.Max(0f, bayCap - arr.JbodBayLiveUsedTb[b]);
                    if (freeVirt <= 0.02f || freePhys <= 0.02f) continue;

                    float score = Math.Min(freeVirt, freePhys * effThin) + freePhys * 2f + arr.LastBaySmartPct[b] * 0.001f;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestBay = b;
                    }
                }
                if (bestBay < 0) break;

                float bCap = MsrStorageArrayMath.GetDriveCapacityTb(arr.LastBayTier[bestBay]);
                float bVirt = Math.Max(0f, bCap * effThin - arr.JbodBayAllocatedTb[bestBay]);
                float bPhys = Math.Max(0f, bCap - arr.JbodBayLiveUsedTb[bestBay]);
                mask |= (byte)(1 << bestBay);
                sumVirt += bVirt;
                gatheredFreePhysTb += bPhys;
            }

            if (gatheredFreePhysTb + 0.02f < reqLive || sumVirt + 0.05f < reqAlloc)
                return 0;

            return mask;
        }

        /// <summary>
        /// Preserves single-server fault isolation for Production Contract LUNs while automatically
        /// rebalancing or appending spillover extent(s) onto healthy sibling Storage Servers whenever
        /// contract scale-up / autonomous Dedicated growth overflows the currently bound server(s)'
        /// physical or virtual headroom. Zero-GC on the 99.99% steady-state fit fast path.
        /// </summary>
        public static bool SpilloverContractExtentsIfNeeded(
            List<MsrVolumeExtent> extents,
            List<MsrStorageArrayState> onlineGroupArrays,
            float totalAllocTb,
            float totalLiveTb,
            float effThin,
            MsrHostingPathKind preferredPath)
        {
            if (extents == null || extents.Count == 0 || onlineGroupArrays == null || onlineGroupArrays.Count == 0)
                return false;
            if (totalAllocTb <= 0.01f && totalLiveTb <= 0.01f)
                return false;

            float reqAlloc = Math.Max(0.1f, totalAllocTb);
            float reqLive = Math.Max(0f, totalLiveTb);

            // Fast path: check if every currently bound extent still fits within its array's physical & virtual room
            bool anyOverflow = false;
            float sumBoundFreeVirt = 0f;
            float sumBoundFreePhys = 0f;
            for (int i = 0; i < extents.Count; i++)
            {
                MsrVolumeExtent ext = extents[i];
                MsrStorageArrayState arr = FindArrayByRefId(onlineGroupArrays, ext.StorageRefId);
                if (arr == null || arr.Health == MsrArrayHealth.Offline || arr.Health == MsrArrayHealth.Empty || arr.UsableTb <= 0.01f)
                    return false;

                float freeVirt = Math.Max(0f, arr.UsableTb * effThin - arr.AllocatedTb);
                float freePhys = Math.Max(0f, arr.UsableTb - arr.LiveUsedTb);
                sumBoundFreeVirt += freeVirt;
                sumBoundFreePhys += freePhys;

                float extAlloc = reqAlloc * ext.ShareWeight;
                float extLive = reqLive * ext.ShareWeight;
                if ((reqLive > 0.01f && extLive > freePhys - 0.02f) || extAlloc > freeVirt + 0.05f)
                    anyOverflow = true;
            }

            if (!anyOverflow)
                return false;

            int originalCount = extents.Count;

            // Recruit minimum additional sibling Storage Servers only if currently bound server(s) cannot hold the contract
            for (int pass = 0; pass < onlineGroupArrays.Count; pass++)
            {
                if (sumBoundFreeVirt >= reqAlloc - 0.02f && sumBoundFreePhys >= reqLive + 0.05f)
                    break;

                MsrStorageArrayState best = null;
                float bestScore = float.MinValue;
                for (int i = 0; i < onlineGroupArrays.Count; i++)
                {
                    MsrStorageArrayState cand = onlineGroupArrays[i];
                    if (cand == null || cand.Health == MsrArrayHealth.Offline || cand.Health == MsrArrayHealth.Empty || cand.UsableTb <= 0.01f)
                        continue;
                    if (ContainsExtentRefId(extents, cand.StorageRefId))
                        continue;

                    float freeVirt = Math.Max(0f, cand.UsableTb * effThin - cand.AllocatedTb);
                    float freePhys = Math.Max(0f, cand.UsableTb - (cand.LiveUsedTb + cand.PendingIncomingLiveTb));
                    if (freeVirt <= 0.05f || freePhys <= 0.05f)
                        continue;

                    float score = Math.Min(freeVirt, freePhys * effThin) * 0.5f;
                    if (preferredPath == MsrHostingPathKind.FinancialTrading)
                    {
                        if (cand.Mode == MsrRaidMode.Raid10) score += 40f;
                        else if (cand.Mode != MsrRaidMode.Jbod) score += 20f;
                    }
                    else if (preferredPath == MsrHostingPathKind.ColdStorage || preferredPath == MsrHostingPathKind.BlackBoxDefense)
                    {
                        if (cand.Mode == MsrRaidMode.Raid5 || cand.Mode == MsrRaidMode.Raid6) score += 40f;
                        else if (cand.Mode == MsrRaidMode.Raid10) score += 20f;
                    }
                    else if (cand.Mode != MsrRaidMode.Jbod)
                    {
                        score += 30f;
                    }
                    if (cand.Health == MsrArrayHealth.Optimal) score += 25f;
                    float ioUtil = cand.EffectiveIoGbps > 0.01f ? MsrStorageArrayMath.Clamp01(cand.LiveIoGbps / cand.EffectiveIoGbps) : 0f;
                    score += 20f * (1f - ioUtil);

                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = cand;
                    }
                }
                if (best == null) break;

                sumBoundFreeVirt += Math.Max(0f, best.UsableTb * effThin - best.AllocatedTb);
                sumBoundFreePhys += Math.Max(0f, best.UsableTb - best.LiveUsedTb);
                extents.Add(new MsrVolumeExtent
                {
                    StorageRefId = best.StorageRefId,
                    BayMask = best.Mode == MsrRaidMode.Jbod ? (byte)0 : (byte)0xFF,
                    ShareWeight = 0f
                });
            }

            if (extents.Count <= 1)
            {
                extents[0].ShareWeight = 1.0f;
                return false;
            }

            // Keep existing array(s) near their safe physical/virtual capacity so only the overflow delta spills to new server(s)
            float allocPerLiveRatio = reqLive > 0.05f ? (reqAlloc / reqLive) : effThin;
            float assignedAlloc = 0f;
            if (extents.Count > originalCount)
            {
                for (int i = 0; i < originalCount; i++)
                {
                    MsrStorageArrayState arr = FindArrayByRefId(onlineGroupArrays, extents[i].StorageRefId);
                    float freeVirt = arr != null ? Math.Max(0f, arr.UsableTb * effThin - arr.AllocatedTb) : 0f;
                    float freePhys = arr != null ? Math.Max(0f, arr.UsableTb - arr.LiveUsedTb) : 0f;
                    float maxSafeAlloc = reqLive > 0.05f
                        ? Math.Min(freeVirt, (freePhys * 0.92f) * allocPerLiveRatio)
                        : freeVirt * 0.95f;
                    float keepAlloc = Math.Max(0.05f, Math.Min(reqAlloc - assignedAlloc, maxSafeAlloc));
                    extents[i].ShareWeight = keepAlloc;
                    assignedAlloc += keepAlloc;
                }

                float spillRemaining = Math.Max(0.05f, reqAlloc - assignedAlloc);
                float newCapSum = 0f;
                for (int i = originalCount; i < extents.Count; i++)
                {
                    MsrStorageArrayState arr = FindArrayByRefId(onlineGroupArrays, extents[i].StorageRefId);
                    float freeVirt = arr != null ? Math.Max(0.05f, arr.UsableTb * effThin - arr.AllocatedTb) : 0.05f;
                    float freePhys = arr != null ? Math.Max(0.05f, arr.UsableTb - arr.LiveUsedTb) : 0.05f;
                    float cap = reqLive > 0.05f ? Math.Min(freeVirt, freePhys * allocPerLiveRatio) : freeVirt;
                    newCapSum += Math.Max(0.05f, cap);
                }

                for (int i = originalCount; i < extents.Count; i++)
                {
                    MsrStorageArrayState arr = FindArrayByRefId(onlineGroupArrays, extents[i].StorageRefId);
                    float freeVirt = arr != null ? Math.Max(0.05f, arr.UsableTb * effThin - arr.AllocatedTb) : 0.05f;
                    float freePhys = arr != null ? Math.Max(0.05f, arr.UsableTb - arr.LiveUsedTb) : 0.05f;
                    float cap = Math.Max(0.05f, reqLive > 0.05f ? Math.Min(freeVirt, freePhys * allocPerLiveRatio) : freeVirt);
                    extents[i].ShareWeight = spillRemaining * (cap / Math.Max(0.05f, newCapSum));
                }
            }
            else
            {
                // Rebalance across already-bound 2+ arrays without adding new arrays
                for (int i = 0; i < extents.Count; i++)
                {
                    MsrStorageArrayState arr = FindArrayByRefId(onlineGroupArrays, extents[i].StorageRefId);
                    float freeVirt = arr != null ? Math.Max(0.05f, arr.UsableTb * effThin - arr.AllocatedTb) : 0.05f;
                    float freePhys = arr != null ? Math.Max(0.05f, arr.UsableTb - arr.LiveUsedTb) : 0.05f;
                    extents[i].ShareWeight = Math.Max(0.05f, reqLive > 0.05f ? Math.Min(freeVirt, freePhys * allocPerLiveRatio) : freeVirt);
                }
            }

            // Normalize weights to 1.0 and clamp against physical capacity so no extent exceeds freePhys
            float wSum = 0f;
            for (int i = 0; i < extents.Count; i++)
                wSum += Math.Max(0.001f, extents[i].ShareWeight);
            float invSum = 1.0f / Math.Max(0.001f, wSum);
            for (int i = 0; i < extents.Count; i++)
                extents[i].ShareWeight = Math.Max(0.001f, extents[i].ShareWeight) * invSum;

            if (reqLive > 0.05f && sumBoundFreePhys >= reqLive - 0.02f)
            {
                float excessW = 0f;
                float slackW = 0f;
                for (int i = 0; i < extents.Count; i++)
                {
                    MsrStorageArrayState arr = FindArrayByRefId(onlineGroupArrays, extents[i].StorageRefId);
                    float freePhys = arr != null ? Math.Max(0.02f, arr.UsableTb - arr.LiveUsedTb - 0.02f) : 0.02f;
                    float maxW = freePhys / reqLive;
                    if (extents[i].ShareWeight > maxW)
                    {
                        excessW += extents[i].ShareWeight - maxW;
                        extents[i].ShareWeight = maxW;
                    }
                    else
                    {
                        slackW += maxW - extents[i].ShareWeight;
                    }
                }
                if (excessW > 0.0001f && slackW > 0.0001f)
                {
                    for (int i = 0; i < extents.Count; i++)
                    {
                        MsrStorageArrayState arr = FindArrayByRefId(onlineGroupArrays, extents[i].StorageRefId);
                        float freePhys = arr != null ? Math.Max(0.02f, arr.UsableTb - arr.LiveUsedTb - 0.02f) : 0.02f;
                        float maxW = freePhys / reqLive;
                        float slack = maxW - extents[i].ShareWeight;
                        if (slack > 0f)
                            extents[i].ShareWeight += Math.Min(slack, excessW * (slack / slackW));
                    }
                }
            }

            // Ensure newly added JBOD extents receive a valid active BayMask
            for (int i = originalCount; i < extents.Count; i++)
            {
                MsrStorageArrayState arr = FindArrayByRefId(onlineGroupArrays, extents[i].StorageRefId);
                if (arr != null && arr.Mode == MsrRaidMode.Jbod && extents[i].BayMask == 0)
                    extents[i].BayMask = MsrStorageTopologyMath.WidenJbodBayMaskForRd(arr, 0, Math.Max(0.5f, reqLive * extents[i].ShareWeight), 0f);
            }
            return true;
        }

        /// <summary>
        /// Deterministically chooses the best candidate bay (7..0) to assign as a standby Hot Spare on a RAID array:
        /// prefers unassigned healthy SSDs first (0 member reshape), then online-releasable member bays where
        /// <see cref="MsrStorageTopologyMath.TryPreviewAssignHotSpare"/> confirms live/allocated capacity still fits.
        /// </summary>
        public static bool TryChooseAutoHotSpareBay(
            MsrStorageArrayState arr,
            float thinRatio,
            byte[] bayTiers,
            bool[] bayOccupied,
            bool[] bayHealthy,
            out int chosenBay,
            out bool shrinksMembers,
            out float projectedUsableTb,
            out string rejectReason)
        {
            chosenBay = -1;
            shrinksMembers = false;
            projectedUsableTb = arr != null ? arr.UsableTb : 0f;
            rejectReason = string.Empty;

            if (arr == null || arr.Mode == MsrRaidMode.Jbod)
            {
                rejectReason = "Hot Spare requires RAIDZ1, RAIDZ2, or Mirrors.";
                return false;
            }
            if (arr.SpareBayIndex >= 0 && arr.SpareBayIndex < 8 && bayOccupied[arr.SpareBayIndex] && bayHealthy[arr.SpareBayIndex])
            {
                rejectReason = $"Bay {arr.SpareBayIndex + 1} is already assigned as Hot Spare.";
                return false;
            }

            string lastReason = "No eligible healthy bay available for Hot Spare.";
            for (int pass = 0; pass < 2; pass++)
            {
                for (int b = 7; b >= 0; b--)
                {
                    if (!bayOccupied[b] || !bayHealthy[b]) continue;
                    if ((arr.EvictedFailedBayMask & (1 << b)) != 0) continue;
                    bool isMember = arr.IsPhysicalBayInLogicalMembers(b);
                    if (pass == 0 && isMember) continue;
                    if (pass == 1 && !isMember) continue;

                    if (MsrStorageTopologyMath.TryPreviewAssignHotSpare(
                            arr, b, thinRatio, bayTiers, bayOccupied, bayHealthy,
                            out _, out float projTb, out bool shrinks, out string rsn))
                    {
                        chosenBay = b;
                        shrinksMembers = shrinks;
                        projectedUsableTb = projTb;
                        rejectReason = string.Empty;
                        return true;
                    }
                    if (!string.IsNullOrEmpty(rsn))
                        lastReason = rsn;
                }
            }

            rejectReason = lastReason;
            return false;
        }

        public static float ScoreArrayPathAffinity(MsrStorageArrayState cand, MsrHostingPathKind preferredPath, bool preferJbodForRd)
        {
            if (cand == null) return 0f;
            float score = 0f;
            if (preferJbodForRd)
            {
                if (cand.Mode == MsrRaidMode.Jbod) score += 40f;
            }
            else if (preferredPath == MsrHostingPathKind.FinancialTrading || preferredPath == MsrHostingPathKind.AiTrainingHosting)
            {
                if (cand.Mode == MsrRaidMode.Raid10) score += 40f;
                else if (cand.Mode != MsrRaidMode.Jbod) score += 20f;
            }
            else if (preferredPath == MsrHostingPathKind.ColdStorage || preferredPath == MsrHostingPathKind.BlackBoxDefense)
            {
                if (cand.Mode == MsrRaidMode.Raid5 || cand.Mode == MsrRaidMode.Raid6) score += 40f;
                else if (cand.Mode == MsrRaidMode.Raid10) score += 20f;
            }
            else if (cand.Mode != MsrRaidMode.Jbod)
            {
                score += 30f;
            }
            if (cand.Health == MsrArrayHealth.Optimal)
                score += 20f;
            return score;
        }

        public static float GetObservedArrayLiveIoGbps(MsrStorageArrayState arr)
        {
            if (arr == null) return 0f;
            float fgNow = arr.LiveIoGbps > arr.MoveIoGbps ? (arr.LiveIoGbps - arr.MoveIoGbps) : 0f;
            float best = fgNow;
            if (arr.PrevTickLiveIoGbps > best) best = arr.PrevTickLiveIoGbps;
            if (arr.SmoothedLiveIoGbps > best) best = arr.SmoothedLiveIoGbps;
            return best;
        }

        /// <summary>
        /// Maximum number of VDEV shelves a single ZVOL can stripe across within one zpool.
        /// Raised from 16 to 64 so large multi-rack storage pools never leave newly added or
        /// post-maintenance shelves stuck at 0.0 TB.
        /// </summary>
        public const int MaxPoolStripeWidth = 64;

        /// <summary>
        /// Computes a ZVOL's natural OpenZFS stripe width (2..12 VDEVs, clamped by pool size &amp; MaxPoolStripeWidth)
        /// based on its capacity quota and peak I/O budget so individual VDEVs in large pools show distinct workloads.
        /// </summary>
        public static int ComputeNaturalStripeWidth(
            float quotaTb, float peakIoGbps, int poolVdevCount, float avgVdevIoGbps)
        {
            if (poolVdevCount <= 1) return poolVdevCount;

            // Bandwidth floor: enough VDEVs so peak contract I/O stays <= 45% of each VDEV's bandwidth
            float safeVdevIo = Math.Max(4.0f, avgVdevIoGbps * 0.45f);
            int byIo = (int)Math.Ceiling(Math.Max(0.5f, peakIoGbps) / safeVdevIo);

            // Capacity tier: small ZVOLs stay localized (2-4 VDEVs); massive ZVOLs stripe wider (8-12 VDEVs)
            int bySize = quotaTb < 25f  ? 2
                       : quotaTb < 75f  ? 4
                       : quotaTb < 160f ? 6
                       : quotaTb < 300f ? 8
                       : 12;

            int desired = Math.Max(2, Math.Max(byIo, bySize));
            return Math.Min(Math.Min(poolVdevCount, MaxPoolStripeWidth), desired);
        }

        /// <summary>
        /// Computes OpenZFS headroom-bounded free-space write weights across active extents:
        ///   rawW_i = max(0.05, freePhysTb_i) * max(0.5, EffectiveIoGbps_i)
        /// Normalized to sum == 1.0, and clamped &lt;= <paramref name="maxSingleWeight"/> (0.65) when activeCount &gt;= 2
        /// so a newly added empty VDEV absorbs a strong write share (~35-65%) without absorbing 96% and self-saturating.
        /// Zero-GC steady state.
        /// </summary>
        public static int ComputeHeadroomBoundedWriteWeights(
            float[] freePhysTb,
            float[] effIoGbps,
            bool[] activeFlags,
            int count,
            float[] dstWeights,
            float maxSingleWeight = 0.65f)
        {
            if (dstWeights == null || count <= 0) return 0;
            int n = Math.Min(count, dstWeights.Length);
            int activeCount = 0;
            int lastActive = -1;
            float sumRaw = 0f;

            for (int i = 0; i < n; i++)
            {
                if (activeFlags != null && !activeFlags[i])
                {
                    dstWeights[i] = 0f;
                    continue;
                }
                float fp = freePhysTb != null ? Math.Max(0.05f, freePhysTb[i]) : 1f;
                float io = effIoGbps != null ? Math.Max(0.5f, effIoGbps[i]) : 1f;
                float raw = fp * io;
                dstWeights[i] = raw;
                sumRaw += raw;
                activeCount++;
                lastActive = i;
            }

            if (activeCount == 0)
                return 0;

            if (activeCount == 1)
            {
                dstWeights[lastActive] = 1.0f;
                return 1;
            }

            if (sumRaw <= 0.0001f)
            {
                float eq = 1.0f / activeCount;
                for (int i = 0; i < n; i++)
                    dstWeights[i] = (activeFlags == null || activeFlags[i]) ? eq : 0f;
                return activeCount;
            }

            float invRaw = 1.0f / sumRaw;
            for (int i = 0; i < n; i++)
                if (activeFlags == null || activeFlags[i]) dstWeights[i] *= invRaw;

            float cap = Math.Max(maxSingleWeight, 1.0f / activeCount);
            if (cap < 0.9999f)
            {
                for (int iter = 0; iter < 4; iter++)
                {
                    float excess = 0f;
                    float uncappedSum = 0f;
                    for (int i = 0; i < n; i++)
                    {
                        if (activeFlags != null && !activeFlags[i]) continue;
                        if (dstWeights[i] > cap + 0.00001f)
                        {
                            excess += dstWeights[i] - cap;
                            dstWeights[i] = cap;
                        }
                        else if (dstWeights[i] < cap - 0.00001f)
                        {
                            uncappedSum += dstWeights[i];
                        }
                    }
                    if (excess <= 0.00001f || uncappedSum <= 0.00001f) break;
                    float scale = excess / uncappedSum;
                    for (int i = 0; i < n; i++)
                    {
                        if ((activeFlags == null || activeFlags[i]) && dstWeights[i] < cap - 0.00001f)
                            dstWeights[i] += dstWeights[i] * scale;
                    }
                }
            }

            float finalSum = 0f;
            for (int i = 0; i < n; i++)
                if (activeFlags == null || activeFlags[i]) finalSum += dstWeights[i];
            if (finalSum > 0.0001f)
            {
                float invFinal = 1.0f / finalSum;
                for (int i = 0; i < n; i++)
                    if (activeFlags == null || activeFlags[i]) dstWeights[i] *= invFinal;
            }
            return activeCount;
        }

        private static readonly float[] _helperFreePhys = new float[MaxPoolStripeWidth];
        private static readonly float[] _helperEffIo    = new float[MaxPoolStripeWidth];
        private static readonly bool[]  _helperActive   = new bool[MaxPoolStripeWidth];

        /// <summary>
        /// Pure-C# convenience overload resolving <paramref name="extents"/> against <paramref name="arrays"/>.
        /// </summary>
        public static int ComputeHeadroomBoundedWriteWeights(
            List<MsrVolumeExtent> extents,
            List<MsrStorageArrayState> arrays,
            float[] dstWeights,
            float maxSingleWeight = 0.65f)
        {
            if (extents == null || dstWeights == null || extents.Count == 0) return 0;
            int count = Math.Min(extents.Count, Math.Min(dstWeights.Length, MaxPoolStripeWidth));
            for (int i = 0; i < count; i++)
            {
                MsrVolumeExtent ext = extents[i];
                MsrStorageArrayState arr = ext != null && !ext.NeedsResync ? FindArrayByRefId(arrays, ext.StorageRefId) : null;
                if (arr != null && arr.Health != MsrArrayHealth.Offline && arr.Health != MsrArrayHealth.Empty && arr.UsableTb > 0.01f)
                {
                    _helperActive[i] = true;
                    _helperFreePhys[i] = Math.Max(0.05f, arr.UsableTb - (arr.LiveUsedTb + arr.PendingIncomingLiveTb));
                    _helperEffIo[i] = Math.Max(0.5f, arr.EffectiveIoGbps);
                }
                else
                {
                    _helperActive[i] = false;
                    _helperFreePhys[i] = 0f;
                    _helperEffIo[i] = 0f;
                }
            }
            return ComputeHeadroomBoundedWriteWeights(_helperFreePhys, _helperEffIo, _helperActive, count, dstWeights, maxSingleWeight);
        }

        /// <summary>
        /// Updates extent ShareWeights for newly written <paramref name="deltaLiveTb"/> while strictly conserving
        /// existing cold blocks on every extent: newTb_i = oldTb_i + deltaLiveTb * writeWeight_i. Zero-GC.
        /// </summary>
        public static void ApplyColdBlockConservingGrowth(
            List<MsrVolumeExtent> extents,
            float oldTotalLiveTb,
            float deltaLiveTb,
            float[] writeWeights)
        {
            if (extents == null || extents.Count == 0 || writeWeights == null || deltaLiveTb <= 0.00001f)
                return;
            float safeOld = Math.Max(0f, oldTotalLiveTb);
            float newTotal = safeOld + deltaLiveTb;
            if (newTotal <= 0.00001f) return;

            float invNewTotal = 1.0f / newTotal;
            float sumW = 0f;
            for (int i = 0; i < extents.Count; i++)
            {
                float oldTb = safeOld * Math.Max(0f, extents[i].ShareWeight);
                float w = i < writeWeights.Length ? Math.Max(0f, writeWeights[i]) : 0f;
                float newW = (oldTb + deltaLiveTb * w) * invNewTotal;
                extents[i].ShareWeight = newW;
                sumW += newW;
            }
            if (sumW > 0.0001f)
            {
                float invSum = 1.0f / sumW;
                for (int i = 0; i < extents.Count; i++)
                    extents[i].ShareWeight *= invSum;
            }
        }

        /// <summary>
        /// Pure-C# per-VDEV byte-conserving, knee-safe OpenZFS TXG commit flush step (shared between runtime
        /// Step 2b and SimBench). Leaves headroom for foreground streaming writes so healthy 40% VDEVs never
        /// falsely cross the 75% SAN delay knee while conserving 100% of buffered dirty bytes. Zero-GC.
        /// </summary>
        public static void StepSingleVdevTxgFlush(MsrStorageArrayState arr, float dt)
        {
            if (arr == null || dt <= 0f || arr.EffectiveIoGbps <= 0.01f) return;

            if (arr.PendingTxgDirtyGb <= 0.0001f && arr.ActiveTxgFlushGBps <= 0.0001f)
            {
                arr.PendingTxgDirtyGb = 0f;
                arr.TxgAgeSec = 0f;
                arr.ActiveTxgFlushGBps = 0f;
                return;
            }

            arr.TxgAgeSec += dt;
            int idHash = unchecked((int)(arr.StorageRefId ^ (arr.StorageRefId >> 32)));
            float staggerSec = 6.5f + (MsrLivingVmSim.DeterministicHash01(idHash, 419) * 2f - 1f) * 2.0f;

            bool shouldFlush = arr.ActiveTxgFlushGBps > 0.0001f
                            || arr.TxgAgeSec >= staggerSec
                            || arr.PendingTxgDirtyGb >= arr.EffectiveIoGbps * 0.90f;
            if (!shouldFlush)
                return;

            float maxSafeFlush = Math.Max(0.25f, arr.EffectiveIoGbps * 0.72f - arr.SmoothedLiveIoGbps * 0.65f);
            if (arr.ActiveTxgFlushGBps <= 0.0001f)
            {
                float targetWindowSec = 2.8f + MsrLivingVmSim.DeterministicHash01(idHash, 733) * 0.7f;
                arr.ActiveTxgFlushGBps = Math.Min(maxSafeFlush, Math.Max(0.05f, arr.PendingTxgDirtyGb / targetWindowSec));
                arr.TxgAgeSec = 0f;
            }

            float rate = Math.Min(arr.ActiveTxgFlushGBps, maxSafeFlush);
            float flushedGb = Math.Min(arr.PendingTxgDirtyGb, rate * dt);
            arr.PendingTxgDirtyGb = Math.Max(0f, arr.PendingTxgDirtyGb - flushedGb);
            if (arr.PendingTxgDirtyGb <= 0.0001f)
                arr.PendingTxgDirtyGb = 0f;

            float actualRate = flushedGb / dt;
            arr.ActiveTxgFlushGBps = arr.PendingTxgDirtyGb > 0f ? actualRate : 0f;
            arr.LiveWriteIoGbps += actualRate;
            arr.LiveIoGbps += actualRate;
        }

        /// <summary>
        /// Multi-Server SAN Pool allocator supporting both:
        ///   - <see cref="MsrPlacementPolicy.Balanced"/>: right-sized parallel striping across <see cref="ComputeNaturalStripeWidth"/> VDEVs
        ///     (recruiting wider up to <see cref="MaxPoolStripeWidth"/> whenever capacity demands it) weighted by EffectiveIoGbps &amp; free TB.
        ///   - <see cref="MsrPlacementPolicy.Consolidated"/>: Best-Fit packing onto already-active warm servers within the
        ///     70% zero-lag I/O envelope &amp; 85% physical TB ceiling (waking standby servers or striping across minimum K
        ///     servers only when needed so workload never lags neighboring VMs and idle servers stay in -50% W NVMe Standby).
        /// Pure C#, zero-GC steady state.
        /// </summary>
        public static bool BindExtentsForPoolPolicy(
            List<MsrVolumeExtent> dst,
            List<MsrStorageArrayState> poolArrays,
            MsrPlacementPolicy policy,
            float needTb,
            float liveTb,
            float estIoGbps,
            float effThin,
            MsrHostingPathKind preferredPath = MsrHostingPathKind.CloudVms,
            bool preferJbodForRd = false,
            int placementSeed = 0)
        {
            if (dst == null) return false;
            dst.Clear();
            if (poolArrays == null || poolArrays.Count == 0) return false;

            float reqVirt = Math.Max(0.1f, needTb);
            float reqLive = Math.Max(0f, liveTb);
            float reqSafeIo = Math.Max(0.15f, estIoGbps);

            if (policy == MsrPlacementPolicy.Balanced && poolArrays.Count > 1)
            {
                // Right-sized OpenZFS striping: target natural stripe width (2..12), recruiting wider if needed for capacity!
                float sumPoolIo = 0f;
                int healthyVdevCount = 0;
                for (int i = 0; i < poolArrays.Count; i++)
                {
                    MsrStorageArrayState a = poolArrays[i];
                    if (a != null && a.Health != MsrArrayHealth.Offline && a.Health != MsrArrayHealth.Empty && a.UsableTb > 0.01f)
                    {
                        sumPoolIo += a.EffectiveIoGbps;
                        healthyVdevCount++;
                    }
                }
                float avgVdevIo = healthyVdevCount > 0 ? (sumPoolIo / healthyVdevCount) : 8.0f;
                int desiredWidth = ComputeNaturalStripeWidth(reqVirt, reqSafeIo, Math.Max(1, healthyVdevCount), avgVdevIo);

                float sumFreeVirt = 0f;
                float sumFreePhys = 0f;
                for (int pass = 0; pass < poolArrays.Count && dst.Count < MaxPoolStripeWidth; pass++)
                {
                    // Stop once natural stripe width is met AND capacity fits with headroom (else keep recruiting!)
                    if (dst.Count >= desiredWidth &&
                        sumFreeVirt >= reqVirt - 0.05f &&
                        (reqLive <= 0.01f || sumFreePhys >= reqLive / 0.85f))
                    {
                        break;
                    }

                    MsrStorageArrayState best = null;
                    float bestScore = float.MinValue;
                    for (int i = 0; i < poolArrays.Count; i++)
                    {
                        MsrStorageArrayState cand = poolArrays[i];
                        if (cand == null || cand.Health == MsrArrayHealth.Offline || cand.Health == MsrArrayHealth.Empty || cand.UsableTb <= 0.01f)
                            continue;
                        if (ContainsExtentRefId(dst, cand.StorageRefId))
                            continue;

                        float freeVirt = Math.Max(0f, cand.UsableTb * effThin - cand.AllocatedTb);
                        float freePhys = Math.Max(0f, cand.UsableTb - (cand.LiveUsedTb + cand.PendingIncomingLiveTb));
                        if (freeVirt <= 0.05f || (reqLive > 0.01f && freePhys <= 0.05f))
                            continue;

                        float obsIo = GetObservedArrayLiveIoGbps(cand);
                        float freeIo = Math.Max(0f, cand.EffectiveIoGbps - obsIo);
                        float tieBreaker = placementSeed != 0
                            ? MsrLivingVmSim.DeterministicHash01(placementSeed, unchecked((int)(cand.StorageRefId ^ (cand.StorageRefId >> 32)))) * 0.05f
                            : 0f;
                        float score = ScoreArrayPathAffinity(cand, preferredPath, preferJbodForRd)
                                    + freeIo * 4.0f
                                    + Math.Min(30f, freePhys * 0.25f)
                                    + tieBreaker;
                        if (score > bestScore)
                        {
                            bestScore = score;
                            best = cand;
                        }
                    }
                    if (best == null) break;

                    sumFreeVirt += Math.Max(0f, best.UsableTb * effThin - best.AllocatedTb);
                    sumFreePhys += Math.Max(0f, best.UsableTb - (best.LiveUsedTb + best.PendingIncomingLiveTb));
                    dst.Add(new MsrVolumeExtent
                    {
                        StorageRefId = best.StorageRefId,
                        BayMask = (byte)0xFF,
                        ShareWeight = 1.0f
                    });
                }

                if (dst.Count > 0 && sumFreeVirt >= reqVirt - 0.05f && (reqLive <= 0.01f || sumFreePhys >= reqLive - 0.05f))
                {
                    AssignBalancedPoolShareWeights(dst, poolArrays, reqVirt, reqLive, effThin);
                    return true;
                }
                dst.Clear();
            }

            if (policy == MsrPlacementPolicy.Consolidated)
            {
                // Pass 1: Best-Fit single ALREADY-WARM server that fits within 70% zero-lag I/O & 85% physical TB
                // Pass 2: Best single STANDBY server that fits within 70% zero-lag I/O & 85% physical TB
                for (int warmPass = 0; warmPass < 2; warmPass++)
                {
                    bool requireWarm = warmPass == 0;
                    MsrStorageArrayState bestSingle = null;
                    float bestScore = float.MinValue;

                    for (int i = 0; i < poolArrays.Count; i++)
                    {
                        MsrStorageArrayState cand = poolArrays[i];
                        if (cand == null || cand.Health == MsrArrayHealth.Offline || cand.Health == MsrArrayHealth.Empty || cand.UsableTb <= 0.01f)
                            continue;

                        bool isWarm = cand.HostedVolumeCount > 0 || cand.AllocatedTb > 0.01f || !cand.IsNvmeStandby && GetObservedArrayLiveIoGbps(cand) > 0.05f;
                        if (requireWarm != isWarm) continue;

                        float freeVirt = Math.Max(0f, cand.UsableTb * effThin - cand.AllocatedTb);
                        float freeSafePhys = Math.Max(0f, cand.UsableTb * MsrStorageArrayMath.SafeConsolidatePhysFrac - (cand.LiveUsedTb + cand.PendingIncomingLiveTb));
                        float maxSafeIo = cand.EffectiveIoGbps * MsrStorageArrayMath.SafeConsolidateIoFrac;
                        float obsIo = GetObservedArrayLiveIoGbps(cand);
                        float freeSafeIo = Math.Max(0f, maxSafeIo - obsIo);

                        if (freeVirt < reqVirt - 0.01f) continue;
                        if (reqLive > 0.01f && freeSafePhys < reqLive - 0.01f) continue;
                        if (freeSafeIo < reqSafeIo - 0.02f) continue;

                        // Best-Fit: prefer fuller warm servers (leaving maximum room elsewhere) while keeping 0 ms lag
                        float usedFrac = maxSafeIo > 0.01f ? MsrStorageArrayMath.Clamp01((obsIo + reqSafeIo) / maxSafeIo) : 0f;
                        float score = ScoreArrayPathAffinity(cand, preferredPath, preferJbodForRd)
                                    + (requireWarm ? (usedFrac * 35f) : (cand.EffectiveIoGbps * 2f + cand.UsableTb * 0.1f));
                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestSingle = cand;
                        }
                    }

                    if (bestSingle != null)
                    {
                        dst.Add(new MsrVolumeExtent
                        {
                            StorageRefId = bestSingle.StorageRefId,
                            BayMask = (byte)0xFF,
                            ShareWeight = 1.0f
                        });
                        return true;
                    }
                }

                // Pass 3: Minimum-K Multi-Server Consolidated Stripe (recruits warm servers first, then wakes only
                // enough standby servers so BOTH TB and 70% zero-lag I/O are satisfied without noisy-neighbor lag!)
                float accVirt = 0f;
                float accSafePhys = 0f;
                float accSafeIo = 0f;
                for (int step = 0; step < poolArrays.Count && dst.Count < MaxPoolStripeWidth; step++)
                {
                    if (dst.Count > 0 &&
                        accVirt >= reqVirt - 0.02f &&
                        (reqLive <= 0.01f || accSafePhys >= reqLive - 0.02f) &&
                        accSafeIo >= reqSafeIo - 0.02f)
                    {
                        break;
                    }

                    MsrStorageArrayState pick = null;
                    float bestScore = float.MinValue;
                    for (int i = 0; i < poolArrays.Count; i++)
                    {
                        MsrStorageArrayState cand = poolArrays[i];
                        if (cand == null || cand.Health == MsrArrayHealth.Offline || cand.Health == MsrArrayHealth.Empty || cand.UsableTb <= 0.01f)
                            continue;
                        if (ContainsExtentRefId(dst, cand.StorageRefId))
                            continue;

                        float freeVirt = Math.Max(0f, cand.UsableTb * effThin - cand.AllocatedTb);
                        float freeSafePhys = Math.Max(0f, cand.UsableTb * MsrStorageArrayMath.SafeConsolidatePhysFrac - (cand.LiveUsedTb + cand.PendingIncomingLiveTb));
                        float freeSafeIo = Math.Max(0f, cand.EffectiveIoGbps * MsrStorageArrayMath.SafeConsolidateIoFrac - GetObservedArrayLiveIoGbps(cand));
                        if (freeVirt <= 0.10f || (reqLive > 0.01f && freeSafePhys <= 0.05f) || freeSafeIo <= 0.15f)
                            continue;

                        bool isWarm = cand.HostedVolumeCount > 0 || cand.AllocatedTb > 0.01f;
                        float score = (isWarm ? 120f : 0f)
                                    + ScoreArrayPathAffinity(cand, preferredPath, preferJbodForRd)
                                    + freeSafeIo * 8.0f
                                    + Math.Min(25f, freeSafePhys * 0.3f);
                        if (score > bestScore)
                        {
                            bestScore = score;
                            pick = cand;
                        }
                    }
                    if (pick == null) break;

                    accVirt += Math.Max(0f, pick.UsableTb * effThin - pick.AllocatedTb);
                    accSafePhys += Math.Max(0f, pick.UsableTb * MsrStorageArrayMath.SafeConsolidatePhysFrac - (pick.LiveUsedTb + pick.PendingIncomingLiveTb));
                    accSafeIo += Math.Max(0f, pick.EffectiveIoGbps * MsrStorageArrayMath.SafeConsolidateIoFrac - GetObservedArrayLiveIoGbps(pick));
                    dst.Add(new MsrVolumeExtent
                    {
                        StorageRefId = pick.StorageRefId,
                        BayMask = (byte)0xFF,
                        ShareWeight = 1.0f
                    });
                }

                if (dst.Count > 0 &&
                    accVirt >= reqVirt - 0.05f &&
                    (reqLive <= 0.01f || accSafePhys >= reqLive - 0.05f))
                {
                    AssignConsolidatedStripeWeights(dst, poolArrays, reqVirt, reqLive, effThin);
                    return true;
                }
                dst.Clear();
            }

            // Fallback: proportional multi-server stripe across all healthy arrays in the Pool
            if (BindProportionalMultiServerStripe(dst, poolArrays, reqVirt, reqLive, effThin))
                return true;

            return false;
        }

        private static void AssignBalancedPoolShareWeights(
            List<MsrVolumeExtent> dst,
            List<MsrStorageArrayState> poolArrays,
            float reqVirt,
            float reqLive,
            float effThin)
        {
            if (dst.Count == 1)
            {
                dst[0].ShareWeight = 1.0f;
                return;
            }

            float wSum = 0f;
            for (int i = 0; i < dst.Count; i++)
            {
                MsrStorageArrayState arr = FindArrayByRefId(poolArrays, dst[i].StorageRefId);
                float io = arr != null ? Math.Max(0.1f, arr.EffectiveIoGbps - GetObservedArrayLiveIoGbps(arr) * 0.5f) : 0.1f;
                dst[i].ShareWeight = io;
                wSum += io;
            }
            float inv = 1.0f / Math.Max(0.0001f, wSum);
            for (int i = 0; i < dst.Count; i++)
                dst[i].ShareWeight *= inv;

            ClampShareWeightsToArrayHeadroom(dst, poolArrays, reqVirt, reqLive, effThin);
        }

        private static void AssignConsolidatedStripeWeights(
            List<MsrVolumeExtent> dst,
            List<MsrStorageArrayState> poolArrays,
            float reqVirt,
            float reqLive,
            float effThin)
        {
            if (dst.Count == 1)
            {
                dst[0].ShareWeight = 1.0f;
                return;
            }

            float wSum = 0f;
            for (int i = 0; i < dst.Count; i++)
            {
                MsrStorageArrayState arr = FindArrayByRefId(poolArrays, dst[i].StorageRefId);
                float freeSafeIo = arr != null
                    ? Math.Max(0.1f, arr.EffectiveIoGbps * MsrStorageArrayMath.SafeConsolidateIoFrac - GetObservedArrayLiveIoGbps(arr))
                    : 0.1f;
                dst[i].ShareWeight = freeSafeIo;
                wSum += freeSafeIo;
            }
            float inv = 1.0f / Math.Max(0.0001f, wSum);
            for (int i = 0; i < dst.Count; i++)
                dst[i].ShareWeight *= inv;

            ClampShareWeightsToArrayHeadroom(dst, poolArrays, reqVirt, reqLive, effThin);
        }

        private static void ClampShareWeightsToArrayHeadroom(
            List<MsrVolumeExtent> dst,
            List<MsrStorageArrayState> poolArrays,
            float reqVirt,
            float reqLive,
            float effThin)
        {
            float excess = 0f;
            float slack = 0f;
            for (int i = 0; i < dst.Count; i++)
            {
                MsrStorageArrayState arr = FindArrayByRefId(poolArrays, dst[i].StorageRefId);
                if (arr == null) continue;
                float freeVirt = Math.Max(0.02f, arr.UsableTb * effThin - arr.AllocatedTb);
                float maxW = freeVirt / Math.Max(0.1f, reqVirt);
                if (reqLive > 0.02f)
                {
                    float freePhys = Math.Max(0.02f, (arr.UsableTb - (arr.LiveUsedTb + arr.PendingIncomingLiveTb)) * 0.90f);
                    float maxPhysW = freePhys / reqLive;
                    if (maxPhysW < maxW) maxW = maxPhysW;
                }
                if (dst[i].ShareWeight > maxW)
                {
                    excess += dst[i].ShareWeight - maxW;
                    dst[i].ShareWeight = maxW;
                }
                else
                {
                    slack += maxW - dst[i].ShareWeight;
                }
            }
            if (excess > 0.0001f && slack > 0.0001f)
            {
                for (int i = 0; i < dst.Count; i++)
                {
                    MsrStorageArrayState arr = FindArrayByRefId(poolArrays, dst[i].StorageRefId);
                    if (arr == null) continue;
                    float freeVirt = Math.Max(0.02f, arr.UsableTb * effThin - arr.AllocatedTb);
                    float maxW = freeVirt / Math.Max(0.1f, reqVirt);
                    if (reqLive > 0.02f)
                    {
                        float freePhys = Math.Max(0.02f, (arr.UsableTb - (arr.LiveUsedTb + arr.PendingIncomingLiveTb)) * 0.90f);
                        float maxPhysW = freePhys / reqLive;
                        if (maxPhysW < maxW) maxW = maxPhysW;
                    }
                    float s = maxW - dst[i].ShareWeight;
                    if (s > 0f)
                        dst[i].ShareWeight += Math.Min(s, excess * (s / slack));
                }
            }

            float norm = 0f;
            for (int i = 0; i < dst.Count; i++) norm += Math.Max(0.001f, dst[i].ShareWeight);
            if (norm > 0.0001f)
            {
                float inv = 1.0f / norm;
                for (int i = 0; i < dst.Count; i++)
                    dst[i].ShareWeight = Math.Max(0.001f, dst[i].ShareWeight) * inv;
            }
        }
    }
}
