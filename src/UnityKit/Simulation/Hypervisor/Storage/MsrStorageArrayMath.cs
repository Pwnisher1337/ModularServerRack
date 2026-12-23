using System;
using System.Collections.Generic;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Pure-C# RAID capacity/health math, silicon lottery wear curves, and zero-GC per-bay write routing.
    /// Shared directly between Unity production code and tools/SimBench.
    /// </summary>
    public static class MsrStorageArrayMath
    {
        public const float EmptyBaySpareDelaySec = 8.0f;
        public const float RdComputeWriteFraction = 0.55f;
        public const float NvmeStandbyIdleWattFactor = 0.50f;
        public const float ZfsCowOptimalCeilingFrac = 0.80f;
        public const float ZfsCowWarnCeilingFrac = 0.92f;
        public const float SafeConsolidateIoFrac = 0.70f;
        public const float SafeConsolidatePhysFrac = 0.85f;
        public const float DrsSpreadIoTriggerFrac = 0.72f;
        public const float DrsReconsolidateIoCeilingFrac = 0.52f;
        public const string DefaultPoolLabel = "Default zpool";
        public const int MaxPoolNameLength = 20;

        public static bool IsDefaultPoolName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return true;
            string s = raw.Trim();
            return string.Equals(s, "Default", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(s, "Default Pool", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(s, DefaultPoolLabel, StringComparison.OrdinalIgnoreCase);
        }

        public static string SanitizePoolName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;

            // Zero-allocation fast path for already-sanitized pool names on hot 0.5 s tick loops
            int len = raw.Length;
            if (len <= MaxPoolNameLength && !char.IsWhiteSpace(raw[0]) && !char.IsWhiteSpace(raw[len - 1]))
            {
                bool dirty = false;
                for (int i = 0; i < len; i++)
                {
                    char ch = raw[i];
                    if (ch == '|' || ch == ',' || ch == '\r' || ch == '\n')
                    {
                        dirty = true;
                        break;
                    }
                }
                if (!dirty)
                {
                    if ((len == 7 && string.Equals(raw, "Default", StringComparison.OrdinalIgnoreCase)) ||
                        (len == 12 && string.Equals(raw, "Default Pool", StringComparison.OrdinalIgnoreCase)) ||
                        (len == 13 && string.Equals(raw, DefaultPoolLabel, StringComparison.OrdinalIgnoreCase)) ||
                        (len == 4 && string.Equals(raw, "Auto", StringComparison.OrdinalIgnoreCase)))
                        return string.Empty;
                    return raw;
                }
            }

            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string s = raw.Replace("|", string.Empty).Replace(",", string.Empty).Replace("\r", string.Empty).Replace("\n", string.Empty).Trim();
            if (s.Length > MaxPoolNameLength)
                s = s.Substring(0, MaxPoolNameLength).Trim();
            if (s.Length == 0 || IsDefaultPoolName(s) || string.Equals(s, "Auto", StringComparison.OrdinalIgnoreCase))
                return string.Empty;
            return s;
        }

        public static string FormatPoolDisplayName(string poolName)
        {
            return IsDefaultPoolName(poolName) ? DefaultPoolLabel : poolName;
        }

        public static string NormalizePreferredPoolStored(string rawPoolName)
        {
            if (string.IsNullOrWhiteSpace(rawPoolName)) return string.Empty;
            string s = rawPoolName.Trim();
            if (string.Equals(s, "Auto", StringComparison.OrdinalIgnoreCase))
                return string.Empty;
            if (IsDefaultPoolName(s))
                return "Default";
            return SanitizePoolName(s);
        }

        public static string FormatPreferredPoolDisplayName(string preferredPoolStored, string autoLabel = "Auto zpool")
        {
            string norm = NormalizePreferredPoolStored(preferredPoolStored);
            if (string.IsNullOrEmpty(norm))
                return autoLabel;
            return IsDefaultPoolName(norm) ? DefaultPoolLabel : norm;
        }

        public static bool IsActiveMemberRole(MsrBayRole role)
        {
            return role == MsrBayRole.Data || role == MsrBayRole.Parity || role == MsrBayRole.Mirror;
        }

        /// <summary>
        /// Determines whether losing live ZVOL storage data immediately fails &amp; terminates the contract
        /// (Severe Catastrophic Breach) vs. applying an immediate heavy penalty while permitting WAN Resync salvage.
        /// Pure C# so SimBench verifies production breach rules directly.
        /// </summary>
        public static bool ShouldStorageDataLossFailContractImmediately(
            MsrStorageDataLossCause cause,
            MsrWorkloadMode mode,
            MsrWorkloadArchetype archetype,
            bool strictZeroThrottle,
            bool batchForbidInterruptions,
            bool requiresBlackBoxL2)
        {
            if (cause == MsrStorageDataLossCause.StorageHostDismantled)
                return true;
            if (mode == MsrWorkloadMode.BatchJob)
                return true;
            if (strictZeroThrottle || batchForbidInterruptions || requiresBlackBoxL2)
                return true;
            if (archetype == MsrWorkloadArchetype.StorageArchival)
                return true;
            return false;
        }

        /// <summary>
        /// Computes fine/reputation breach multipliers (relative to ComputeActiveBreachPenalty) and instant SLA crash
        /// for catastrophic storage data loss events. Pure C# for direct SimBench verification.
        /// </summary>
        public static void ComputeStorageDataLossPenaltyMultipliers(
            MsrStorageDataLossCause cause,
            bool isImmediateFailure,
            out float fineScale,
            out float repScale,
            out float slaHealthShock)
        {
            if (cause == MsrStorageDataLossCause.StorageHostDismantled)
            {
                fineScale = 1.50f;
                repScale = 1.50f;
                slaHealthShock = 100f;
                return;
            }

            if (isImmediateFailure)
            {
                bool reckless = cause == MsrStorageDataLossCause.RecklessDrivePull;
                fineScale = reckless ? 1.35f : 1.15f;
                repScale = reckless ? 1.35f : 1.15f;
                slaHealthShock = 100f;
                return;
            }

            bool isRecklessPull = cause == MsrStorageDataLossCause.RecklessDrivePull;
            fineScale = isRecklessPull ? 0.65f : 0.50f;
            repScale = isRecklessPull ? 0.65f : 0.50f;
            slaHealthShock = isRecklessPull ? 35f : 30f;
        }

        // Pure-C# drive spec lookup (mirrors MsrHardwareSpecs.DriveTiers so SimBench needs no UnityEngine)
        public static float GetDriveCapacityTb(int tier)
        {
            switch (ClampInt(tier, 1, 4))
            {
                case 1:  return 4f;
                case 2:  return 12f;
                case 3:  return 32f;
                default: return 80f;
            }
        }

        public static float GetDriveThroughputGbps(int tier)
        {
            switch (ClampInt(tier, 1, 4))
            {
                case 1:  return 1.0f;
                case 2:  return 2.5f;
                case 3:  return 6.0f;
                default: return 14.0f;
            }
        }

        public static float GetDriveEnduranceGb(int tier)
        {
            switch (ClampInt(tier, 1, 4))
            {
                case 1:  return 36_000f;
                case 2:  return 140_000f;
                case 3:  return 950_000f;
                default: return 5_000_000f;
            }
        }

        public static float ClampFloat(float v, float min, float max) => v < min ? min : (v > max ? max : v);
        public static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
        public static int ClampInt(int v, int min, int max) => v < min ? min : (v > max ? max : v);

        public static int PackSignedNibbles(sbyte[] vals)
        {
            int packed = 0;
            for (int i = 0; i < 8; i++)
            {
                int n = (vals != null && i < vals.Length && vals[i] >= 0 && vals[i] < 8) ? vals[i] : 0xF;
                packed |= (n & 0xF) << (i * 4);
            }
            return packed;
        }

        public static int PackUnsignedNibbles(byte[] vals)
        {
            int packed = 0;
            for (int i = 0; i < 8; i++)
            {
                int n = (vals != null && i < vals.Length) ? (vals[i] & 0xF) : 0;
                packed |= n << (i * 4);
            }
            return packed;
        }

        public static sbyte UnpackSignedNibble(int packed, int idx)
        {
            int n = (packed >> (idx * 4)) & 0xF;
            return n == 0xF ? (sbyte)-1 : (sbyte)n;
        }

        public static byte UnpackUnsignedNibble(int packed, int idx)
        {
            return (byte)((packed >> (idx * 4)) & 0xF);
        }

        public static int GetMinLogicalMembers(MsrRaidMode mode)
        {
            switch (mode)
            {
                case MsrRaidMode.Raid5:  return 3;
                case MsrRaidMode.Raid6:  return 4;
                case MsrRaidMode.Raid10: return 2; // even K = 2P (1..4 mirror pairs)
                default:                 return 1;
            }
        }

        public static int GetFaultTolerance(MsrRaidMode mode)
        {
            switch (mode)
            {
                case MsrRaidMode.Raid5:  return 1;
                case MsrRaidMode.Raid6:  return 2;
                case MsrRaidMode.Raid10: return 1; // per mirror pair (up to N/2 across distinct pairs)
                default:                 return 0;
            }
        }

        public static float GetWriteAmplification(MsrRaidMode mode)
        {
            switch (mode)
            {
                case MsrRaidMode.Raid5:  return 1.30f;
                case MsrRaidMode.Raid6:  return 1.50f;
                case MsrRaidMode.Raid10: return 2.00f;
                default:                 return 1.00f;
            }
        }

        public static float GetDegradedWearMultiplier(MsrRaidMode mode, byte faultCount)
        {
            if (faultCount == 0 || mode == MsrRaidMode.Jbod) return 1.0f;
            switch (mode)
            {
                case MsrRaidMode.Raid5:  return 1.25f;
                case MsrRaidMode.Raid6:  return faultCount >= 2 ? 1.35f : 1.15f;
                case MsrRaidMode.Raid10: return 1.15f;
                default:                 return 1.0f;
            }
        }

        public static string FormatRaidModeShort(MsrRaidMode mode)
        {
            switch (mode)
            {
                case MsrRaidMode.Raid5:  return "RAIDZ1";
                case MsrRaidMode.Raid6:  return "RAIDZ2";
                case MsrRaidMode.Raid10: return "Mirrors";
                default:                 return "Stripe";
            }
        }

        public static string FormatRaidGeometryShort(MsrRaidMode mode, int memberCount)
        {
            switch (mode)
            {
                case MsrRaidMode.Raid5:  return memberCount >= 3 ? $"RAIDZ1 · {memberCount - 1}D+1P" : "RAIDZ1";
                case MsrRaidMode.Raid6:  return memberCount >= 4 ? $"RAIDZ2 · {memberCount - 2}D+2P" : "RAIDZ2";
                case MsrRaidMode.Raid10: return memberCount >= 2 ? $"Mirrors · {memberCount / 2}x2M" : "Mirrors";
                default:                 return $"Stripe · {memberCount}D";
            }
        }

        public static string FormatArrayHealthShort(MsrArrayHealth health)
        {
            switch (health)
            {
                case MsrArrayHealth.Optimal:    return "OPTIMAL";
                case MsrArrayHealth.Degraded:   return "DEGRADED";
                case MsrArrayHealth.Rebuilding: return "REBUILDING";
                case MsrArrayHealth.Offline:    return "OFFLINE";
                default:                        return "EMPTY";
            }
        }

        public static string FormatBayRoleShort(MsrBayRole role)
        {
            switch (role)
            {
                case MsrBayRole.Data:          return "DATA";
                case MsrBayRole.Parity:        return "PAR";
                case MsrBayRole.Mirror:        return "MIR";
                case MsrBayRole.HotSpare:      return "SPARE";
                case MsrBayRole.Rebuilding:    return "REBLD";
                case MsrBayRole.Failed:        return "FAIL";
                case MsrBayRole.EvictedFailed: return "EVICT";
                case MsrBayRole.Unassigned:    return "FREE";
                default:                       return "EMPTY";
            }
        }

        /// <summary>
        /// Deterministic 3-bin SSD silicon lottery wear multiplier [0.50x..2.60x] using SplitMix64:
        ///   - Bottom 20% ("LOW" silicon winner): [0.50x..0.75x]
        ///   - Middle 70% ("NOMINAL"):            [0.78x..1.38x]
        ///   - Top 10% ("FAST" early lemon):      [1.75x..2.60x]
        /// </summary>
        public static float ComputeDriveWearFactor(long referenceId)
        {
            ulong z = unchecked((ulong)referenceId + 0x9E3779B97F4A7C15UL);
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            z ^= (z >> 31);
            float u = (z & 0xFFFFFFUL) / (float)0xFFFFFF;
            if (u < 0.20f)
                return 0.50f + (u / 0.20f) * 0.25f;
            if (u < 0.90f)
                return 0.78f + ((u - 0.20f) / 0.70f) * 0.60f;
            return 1.75f + ((u - 0.90f) / 0.10f) * 0.85f;
        }

        public static string GetWearRateTag(float wearFactor, byte smartHealthPct)
        {
            if (smartHealthPct > 95) return string.Empty;
            if (wearFactor > 1.65f) return "FAST";
            if (wearFactor < 0.75f) return "LOW";
            return "NOMINAL";
        }

        /// <summary>
        /// Exact Section 3.4 write-fraction profile per Hosting Path, Workload Mode, and VM microservice role.
        /// </summary>
        public static float GetOperationalWriteFraction(MsrHostingPathKind path, MsrWorkloadMode mode, MsrVmClass vmClass)
        {
            switch (path)
            {
                case MsrHostingPathKind.FinancialTrading:
                    if (vmClass == MsrVmClass.Memory) return 0.68f;
                    if (vmClass == MsrVmClass.Control) return 0.30f;
                    return 0.62f;

                case MsrHostingPathKind.AiTrainingHosting:
                case MsrHostingPathKind.ScientificSims:
                    if (vmClass == MsrVmClass.Memory) return 0.62f;
                    if ((vmClass == MsrVmClass.Accelerator || vmClass == MsrVmClass.Compute) && mode == MsrWorkloadMode.BatchJob)
                        return 0.60f;
                    return mode == MsrWorkloadMode.BatchJob ? 0.58f : 0.42f;

                case MsrHostingPathKind.CadRendering:
                    if (vmClass == MsrVmClass.Accelerator) return 0.50f;
                    if (vmClass == MsrVmClass.Storage) return 0.25f;
                    return 0.48f;

                case MsrHostingPathKind.BlackBoxDefense:
                    if (vmClass == MsrVmClass.Memory || vmClass == MsrVmClass.Compute) return 0.58f;
                    if (vmClass == MsrVmClass.App || vmClass == MsrVmClass.Control) return 0.36f;
                    return mode == MsrWorkloadMode.BatchJob ? 0.56f : 0.44f;

                case MsrHostingPathKind.CloudVms:
                    if (vmClass == MsrVmClass.Memory) return 0.62f;
                    if (vmClass == MsrVmClass.App) return 0.34f;
                    if (vmClass == MsrVmClass.Control) return 0.22f;
                    return 0.36f;

                case MsrHostingPathKind.MediaEntertainment:
                    if (vmClass == MsrVmClass.EdgeNet) return 0.18f;
                    if (vmClass == MsrVmClass.Storage) return 0.22f;
                    return 0.20f;

                case MsrHostingPathKind.ColdStorage:
                    if (vmClass == MsrVmClass.Storage) return 0.14f;
                    if (vmClass == MsrVmClass.Control) return 0.22f;
                    return 0.14f;

                default:
                    return 0.36f;
            }
        }

        public static float ComputeRebuildTotalGb(float liveUsedTb)
        {
            if (liveUsedTb < 0.05f) return 0f;
            return ClampFloat(liveUsedTb * 8.0f, 40f, 1800f);
        }

        /// <summary>
        /// Computes OpenZFS VDEV formatting / initialization (<c>zpool initialize</c>) workload in GB
        /// scaled by member raw TB and topology metadata complexity (~12–29 s across Tiers 1–4).
        /// </summary>
        public static float ComputeVdevFormatTotalGb(float rawMemberTb, MsrRaidMode targetMode)
        {
            if (rawMemberTb <= 0.01f) return 0f;
            float modeMult = targetMode == MsrRaidMode.Raid6 ? 1.25f
                           : targetMode == MsrRaidMode.Raid5 ? 1.00f
                           : targetMode == MsrRaidMode.Raid10 ? 0.85f
                           : 0.65f;
            return ClampFloat(rawMemberTb * 0.60f * modeMult, 12f, 400f);
        }

        public static float ComputeMoveTotalGb(float extentLiveTb)
        {
            return ClampFloat(extentLiveTb * 12.0f, 20f, 2400f);
        }

        public static float ComputeZfsCowSpaceDelayMs(float physFill01, bool isSanFull)
        {
            if (isSanFull || physFill01 >= 0.998f) return 55f;
            if (physFill01 <= ZfsCowOptimalCeilingFrac) return 0f;
            if (physFill01 <= ZfsCowWarnCeilingFrac)
            {
                float t = (physFill01 - ZfsCowOptimalCeilingFrac) / (ZfsCowWarnCeilingFrac - ZfsCowOptimalCeilingFrac);
                return t * t * 6.0f;
            }
            float tHigh = Clamp01((physFill01 - ZfsCowWarnCeilingFrac) / (0.998f - ZfsCowWarnCeilingFrac));
            return 6.0f + tHigh * tHigh * 22.0f;
        }

        public static float ComputeArraySanIoDelayMs(float liveIoGbps, float effectiveIoGbps, bool isSanFull, float physFill01 = 0f)
        {
            if (isSanFull) return 55f;
            float cowDelay = ComputeZfsCowSpaceDelayMs(physFill01, isSanFull: false);
            if (effectiveIoGbps <= 0.01f) return liveIoGbps > 0.01f ? 55f : cowDelay;
            float util = liveIoGbps / effectiveIoGbps;
            float ioDelay = 0f;
            if (util > 0.75f)
            {
                if (util <= 1.0f)
                {
                    float t = (util - 0.75f) / 0.25f;
                    ioDelay = t * t * 14f;
                }
                else
                {
                    float over = ClampFloat(util - 1.0f, 0f, 1.5f);
                    ioDelay = 14f + over * 30f;
                }
            }
            return ClampFloat(ioDelay + cowDelay, 0f, 55f);
        }

        public static int CountBits(byte mask)
        {
            int c = 0;
            for (int i = 0; i < 8; i++)
                if ((mask & (1 << i)) != 0) c++;
            return c;
        }

        public static string FormatBayMaskShort(byte bayMask, MsrRaidMode mode)
        {
            if (mode != MsrRaidMode.Jbod || bayMask == 0xFF) return "Striped";
            if (bayMask == 0) return "None";
            int count = CountBits(bayMask);
            if (count == 8) return "B1-B8";
            if (count == 1)
            {
                for (int i = 0; i < 8; i++)
                    if ((bayMask & (1 << i)) != 0) return "B" + (i + 1);
            }
            var sb = new System.Text.StringBuilder(16);
            int runStart = -1;
            for (int i = 0; i <= 8; i++)
            {
                bool on = i < 8 && (bayMask & (1 << i)) != 0;
                if (on && runStart < 0) runStart = i;
                else if (!on && runStart >= 0)
                {
                    if (sb.Length > 0) sb.Append(',');
                    int runEnd = i - 1;
                    if (runStart == runEnd) sb.Append('B').Append(runStart + 1);
                    else sb.Append('B').Append(runStart + 1).Append('-').Append(runEnd + 1);
                    runStart = -1;
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// Thread-safe, zero-GC capacity &amp; health evaluator taking a local MsrStorageUnitArrayMirror
        /// and 8-bay tier/presence values (safe to call from OnAtmosphericTick via ComputeUnitCapacityUncached).
        /// </summary>
        public static void ComputeCapacityFromMirror(
            in MsrStorageUnitArrayMirror mirror,
            byte t0, byte t1, byte t2, byte t3, byte t4, byte t5, byte t6, byte t7,
            bool h0, bool h1, bool h2, bool h3, bool h4, bool h5, bool h6, bool h7,
            out float usableTb,
            out float effectiveIoGbps,
            out MsrArrayHealth health,
            out byte activeMembers,
            out byte faultCount)
        {
            usableTb = 0f;
            effectiveIoGbps = 0f;
            health = MsrArrayHealth.Empty;
            activeMembers = 0;
            faultCount = 0;

            bool anyHealthy = h0 || h1 || h2 || h3 || h4 || h5 || h6 || h7;
            if (!mirror.HasInitializedState || mirror.Mode == MsrRaidMode.Jbod)
            {
                int spare = mirror.HasInitializedState ? mirror.SpareBayIndex : -1;
                for (int b = 0; b < 8; b++)
                {
                    if (b == spare) continue;
                    bool hb = GetBool8(b, h0, h1, h2, h3, h4, h5, h6, h7);
                    byte tb = GetByte8(b, t0, t1, t2, t3, t4, t5, t6, t7);
                    if (hb && tb > 0)
                    {
                        usableTb += GetDriveCapacityTb(tb);
                        effectiveIoGbps += GetDriveThroughputGbps(tb);
                        activeMembers++;
                    }
                }
                if (mirror.HasInitializedState &&
                    mirror.RebuildingBayIndex == MsrStorageArrayState.VdevFormatInitIndex &&
                    anyHealthy)
                {
                    usableTb = 0f;
                    effectiveIoGbps = 0f;
                    health = MsrArrayHealth.Rebuilding;
                    return;
                }
                health = anyHealthy ? MsrArrayHealth.Optimal : MsrArrayHealth.Empty;
                return;
            }

            int n = mirror.MemberCount > 8 ? 8 : mirror.MemberCount;
            if (n < GetMinLogicalMembers(mirror.Mode) || (mirror.Mode == MsrRaidMode.Raid10 && (n & 1) != 0))
            {
                health = anyHealthy ? MsrArrayHealth.Offline : MsrArrayHealth.Empty;
                return;
            }

            bool isParityInit = mirror.RebuildingBayIndex == MsrStorageArrayState.ParityInitRebuildIndex;
            bool isVdevFormat = mirror.RebuildingBayIndex == MsrStorageArrayState.VdevFormatInitIndex;
            bool isRebuilding = mirror.RebuildingBayIndex >= 0 || isParityInit || isVdevFormat;
            int healthyCount = 0;
            int faults = 0;

            if (mirror.Mode == MsrRaidMode.Raid10)
            {
                int pairCount = n / 2;
                float usableSum = 0f;
                float pairIoSum = 0f;
                int deadPairs = 0;
                bool anyPairDegraded = false;

                for (int p = 0; p < pairCount; p++)
                {
                    sbyte bA = UnpackSignedNibble(mirror.PackedLogicalBays, 2 * p);
                    sbyte bB = UnpackSignedNibble(mirror.PackedLogicalBays, 2 * p + 1);
                    byte lkA = UnpackUnsignedNibble(mirror.PackedLastKnownTiers, 2 * p);
                    byte lkB = UnpackUnsignedNibble(mirror.PackedLastKnownTiers, 2 * p + 1);

                    bool okA = bA >= 0 && bA < 8 && (mirror.EvictedFailedBayMask & (1 << bA)) == 0 &&
                               GetBool8(bA, h0, h1, h2, h3, h4, h5, h6, h7) && mirror.RebuildingBayIndex != bA;
                    bool okB = bB >= 0 && bB < 8 && (mirror.EvictedFailedBayMask & (1 << bB)) == 0 &&
                               GetBool8(bB, h0, h1, h2, h3, h4, h5, h6, h7) && mirror.RebuildingBayIndex != bB;

                    byte tA = okA ? GetByte8(bA, t0, t1, t2, t3, t4, t5, t6, t7) : lkA;
                    byte tB = okB ? GetByte8(bB, t0, t1, t2, t3, t4, t5, t6, t7) : lkB;
                    if (tA == 0) tA = tB;
                    if (tB == 0) tB = tA;

                    if (okA) healthyCount++; else faults++;
                    if (okB) healthyCount++; else faults++;

                    if (!okA && !okB)
                    {
                        deadPairs++;
                        continue;
                    }
                    if (!okA || !okB)
                        anyPairDegraded = true;

                    usableSum += Math.Min(GetDriveCapacityTb(tA > 0 ? tA : 1), GetDriveCapacityTb(tB > 0 ? tB : 1));
                    pairIoSum += Math.Min(GetDriveThroughputGbps(tA > 0 ? tA : 1), GetDriveThroughputGbps(tB > 0 ? tB : 1));
                }

                activeMembers = (byte)healthyCount;
                faultCount = (byte)faults;
                if (deadPairs > 0 || pairCount < 1)
                {
                    usableTb = 0f;
                    effectiveIoGbps = 0f;
                    health = MsrArrayHealth.Offline;
                    return;
                }

                if (isVdevFormat)
                {
                    usableTb = 0f;
                    effectiveIoGbps = 0f;
                    health = MsrArrayHealth.Rebuilding;
                    return;
                }

                usableTb = usableSum;
                effectiveIoGbps = Math.Max(0.1f, pairIoSum * 1.25f * (anyPairDegraded ? 0.85f : 1.0f));
                health = isRebuilding ? MsrArrayHealth.Rebuilding : (anyPairDegraded ? MsrArrayHealth.Degraded : MsrArrayHealth.Optimal);
                return;
            }

            // RAID 5: sum(TB_m) - max_1(TB_m), (sum(IO_m) - max_1(IO_m)) * degMult
            // RAID 6: sum(TB_m) - max_1(TB_m) - max_2(TB_m), (sum(IO_m) - max_1(IO_m) - max_2(IO_m)) * degMult
            float sumCap = 0f, maxCap1 = 0f, maxCap2 = 0f;
            float sumIo = 0f, maxIo1 = 0f, maxIo2 = 0f;
            int tierCount = 0;

            for (int m = 0; m < n; m++)
            {
                sbyte b = UnpackSignedNibble(mirror.PackedLogicalBays, m);
                byte lk = UnpackUnsignedNibble(mirror.PackedLastKnownTiers, m);
                bool ok = b >= 0 && b < 8 && (mirror.EvictedFailedBayMask & (1 << b)) == 0 &&
                          GetBool8(b, h0, h1, h2, h3, h4, h5, h6, h7) && mirror.RebuildingBayIndex != b;
                byte tier = ok ? GetByte8(b, t0, t1, t2, t3, t4, t5, t6, t7) : lk;
                if (tier > 0)
                {
                    float cTb = GetDriveCapacityTb(tier);
                    float cIo = GetDriveThroughputGbps(tier);
                    sumCap += cTb;
                    if (cTb >= maxCap1) { maxCap2 = maxCap1; maxCap1 = cTb; }
                    else if (cTb > maxCap2) { maxCap2 = cTb; }

                    sumIo += cIo;
                    if (cIo >= maxIo1) { maxIo2 = maxIo1; maxIo1 = cIo; }
                    else if (cIo > maxIo2) { maxIo2 = cIo; }
                    tierCount++;
                }
                if (ok) healthyCount++;
                else faults++;
            }

            activeMembers = (byte)healthyCount;
            faultCount = (byte)faults;
            int tolerance = GetFaultTolerance(mirror.Mode);
            if (faults > tolerance || tierCount == 0)
            {
                usableTb = 0f;
                effectiveIoGbps = 0f;
                health = MsrArrayHealth.Offline;
                return;
            }

            if (isVdevFormat)
            {
                usableTb = 0f;
                effectiveIoGbps = 0f;
                health = MsrArrayHealth.Rebuilding;
                return;
            }

            usableTb = mirror.Mode == MsrRaidMode.Raid6
                ? Math.Max(0f, sumCap - maxCap1 - maxCap2)
                : Math.Max(0f, sumCap - maxCap1);

            float baseIo = mirror.Mode == MsrRaidMode.Raid6
                ? Math.Max(0.1f, sumIo - maxIo1 - maxIo2)
                : Math.Max(0.1f, sumIo - maxIo1);

            float degMult = 1.0f;
            if (mirror.Mode == MsrRaidMode.Raid5 && faults >= 1) degMult = 0.75f;
            else if (mirror.Mode == MsrRaidMode.Raid6 && faults == 1) degMult = 0.85f;
            else if (mirror.Mode == MsrRaidMode.Raid6 && faults >= 2) degMult = 0.65f;

            effectiveIoGbps = Math.Max(0.1f, baseIo * degMult);
            health = isRebuilding ? MsrArrayHealth.Rebuilding : (faults > 0 ? MsrArrayHealth.Degraded : MsrArrayHealth.Optimal);
        }

        /// <summary>
        /// Full authoritative array evaluator updating BayRoles[0..7], capacity, I/O, and health on MsrStorageArrayState.
        /// </summary>
        public static void EvaluateArrayCapacityAndHealth(
            MsrStorageArrayState arr,
            byte[] bayTiers,
            bool[] bayOccupied,
            bool[] bayHealthy)
        {
            if (arr == null) return;
            for (int b = 0; b < 8; b++)
                arr.BayRoles[b] = MsrBayRole.Empty;

            float rawTb = 0f;
            for (int b = 0; b < 8; b++)
            {
                if (bayOccupied[b] && bayHealthy[b] && b != arr.SpareBayIndex && (arr.EvictedFailedBayMask & (1 << b)) == 0)
                    rawTb += GetDriveCapacityTb(bayTiers[b]);
            }
            arr.RawOnlineTb = rawTb;

            // Validate SpareBayIndex still holds a healthy SSD
            if (arr.SpareBayIndex >= 0 && arr.SpareBayIndex < 8)
            {
                if (!bayOccupied[arr.SpareBayIndex] || !bayHealthy[arr.SpareBayIndex] ||
                    (arr.EvictedFailedBayMask & (1 << arr.SpareBayIndex)) != 0)
                {
                    arr.SpareBayIndex = -1;
                }
            }

            if (arr.Mode == MsrRaidMode.Jbod)
            {
                arr.SpareBayIndex = -1;
                arr.EvictedFailedBayMask = 0;
                arr.MemberCount = 0;
                for (int b = 0; b < 8; b++)
                {
                    arr.LastKnownMemberTiers[b] = 0;
                    arr.LogicalMemberBays[b] = -1;
                    if (!bayOccupied[b])
                    {
                        arr.BayRoles[b] = MsrBayRole.Empty;
                    }
                    else if (!bayHealthy[b])
                    {
                        arr.BayRoles[b] = MsrBayRole.Failed;
                    }
                    else
                    {
                        arr.BayRoles[b] = arr.IsVdevFormatInit ? MsrBayRole.Rebuilding : MsrBayRole.Data;
                        arr.LogicalMemberBays[arr.MemberCount] = (sbyte)b;
                        arr.LastKnownMemberTiers[arr.MemberCount] = bayTiers[b];
                        arr.MemberCount++;
                    }
                }
            }
            else
            {
                int n = arr.MemberCount > 8 ? 8 : arr.MemberCount;
                for (int b = 0; b < 8; b++)
                {
                    if (!bayOccupied[b])
                    {
                        arr.BayRoles[b] = MsrBayRole.Empty;
                    }
                    else if ((arr.EvictedFailedBayMask & (1 << b)) != 0)
                    {
                        arr.BayRoles[b] = MsrBayRole.EvictedFailed;
                    }
                    else if (!bayHealthy[b])
                    {
                        arr.BayRoles[b] = MsrBayRole.Failed;
                    }
                    else if (b == arr.SpareBayIndex)
                    {
                        arr.BayRoles[b] = MsrBayRole.HotSpare;
                    }
                    else if (b == arr.RebuildingBayIndex && arr.IsAnyRebuildActive)
                    {
                        arr.BayRoles[b] = MsrBayRole.Rebuilding;
                    }
                    else
                    {
                        int logSlot = arr.GetLogicalMemberSlot(b);
                        if (logSlot >= 0)
                        {
                            if (arr.IsParityInitRebuild || arr.IsVdevFormatInit)
                                arr.BayRoles[b] = MsrBayRole.Rebuilding;
                            else if (arr.Mode == MsrRaidMode.Raid5 && logSlot == n - 1)
                                arr.BayRoles[b] = MsrBayRole.Parity;
                            else if (arr.Mode == MsrRaidMode.Raid6 && logSlot >= n - 2)
                                arr.BayRoles[b] = MsrBayRole.Parity;
                            else if (arr.Mode == MsrRaidMode.Raid10 && (logSlot & 1) == 1)
                                arr.BayRoles[b] = MsrBayRole.Mirror;
                            else
                                arr.BayRoles[b] = MsrBayRole.Data;
                        }
                        else
                        {
                            arr.BayRoles[b] = MsrBayRole.Unassigned;
                        }
                    }
                }
            }

            MsrStorageUnitArrayMirror mirror = arr.BuildMirror();
            ComputeCapacityFromMirror(
                in mirror,
                bayTiers[0], bayTiers[1], bayTiers[2], bayTiers[3], bayTiers[4], bayTiers[5], bayTiers[6], bayTiers[7],
                bayOccupied[0] && bayHealthy[0], bayOccupied[1] && bayHealthy[1], bayOccupied[2] && bayHealthy[2], bayOccupied[3] && bayHealthy[3],
                bayOccupied[4] && bayHealthy[4], bayOccupied[5] && bayHealthy[5], bayOccupied[6] && bayHealthy[6], bayOccupied[7] && bayHealthy[7],
                out float usableTb,
                out float effIo,
                out MsrArrayHealth health,
                out byte actMembers,
                out byte faults);

            arr.UsableTb = usableTb;
            arr.EffectiveIoGbps = effIo;
            arr.Health = health;
            arr.ActiveLogicalMembers = actMembers;
            arr.ActiveLogicalFaults = faults;
        }

        private static bool GetBool8(int idx, bool b0, bool b1, bool b2, bool b3, bool b4, bool b5, bool b6, bool b7)
        {
            switch (idx)
            {
                case 0:  return b0;
                case 1:  return b1;
                case 2:  return b2;
                case 3:  return b3;
                case 4:  return b4;
                case 5:  return b5;
                case 6:  return b6;
                default: return b7;
            }
        }

        private static byte GetByte8(int idx, byte b0, byte b1, byte b2, byte b3, byte b4, byte b5, byte b6, byte b7)
        {
            switch (idx)
            {
                case 0:  return b0;
                case 1:  return b1;
                case 2:  return b2;
                case 3:  return b3;
                case 4:  return b4;
                case 5:  return b5;
                case 6:  return b6;
                default: return b7;
            }
        }
    }
}
