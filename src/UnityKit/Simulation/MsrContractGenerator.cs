using System;
using System.Collections.Generic;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Procedural offer &amp; customer Change Order generator powered by the 104-contract
    /// <see cref="MsrContractCatalog"/> across all 8 Hosting Paths (Tiers 1-4).
    /// Payloads are calibrated for snappy Stationeers pacing (10-90 s Downloads and Migrations on matching hardware).
    /// </summary>
    public static class MsrContractGenerator
    {
        public static string GetPathShortName(MsrHostingPathKind path)
        {
            switch (path)
            {
                case MsrHostingPathKind.CloudVms:           return "Cloud VMs";
                case MsrHostingPathKind.ScientificSims:     return "Scientific Sims";
                case MsrHostingPathKind.ColdStorage:        return "Cold Storage";
                case MsrHostingPathKind.AiTrainingHosting:  return "AI Training/Host";
                case MsrHostingPathKind.FinancialTrading:   return "Financial Node";
                case MsrHostingPathKind.MediaEntertainment: return "Media / VR CDN";
                case MsrHostingPathKind.CadRendering:       return "CAD Rendering";
                case MsrHostingPathKind.BlackBoxDefense:    return "Black Box Defense";
                default:                                    return "Hosting";
            }
        }

        public static string GetContractSizeShort(MsrContractSize size)
        {
            switch (size)
            {
                case MsrContractSize.Low:            return "LOW";
                case MsrContractSize.Medium:         return "MED";
                case MsrContractSize.High:           return "HIGH";
                case MsrContractSize.DedicatedGroup: return "DEDICATED";
                default:                             return "LOW";
            }
        }

        public static string GetContractSizeFull(MsrContractSize size)
        {
            switch (size)
            {
                case MsrContractSize.Low:            return "Low (3–8 VMs)";
                case MsrContractSize.Medium:         return "Medium (8–16 VMs)";
                case MsrContractSize.High:           return "High (16–36 VMs)";
                case MsrContractSize.DedicatedGroup: return "Dedicated Group (Exclusive)";
                default:                             return "Low (3–8 VMs)";
            }
        }

        public static MsrContractSize InferSizeFromVmCount(int startVms, int maxVms)
        {
            if (maxVms >= 16 || startVms >= 16) return MsrContractSize.High;
            if (maxVms >= 9 || startVms >= 8) return MsrContractSize.Medium;
            return MsrContractSize.Low;
        }

        public static string FormatDedicatedFloorSummary(
            int minHosts, int minCpu, int minRam, int minGpuCores, int minGpuVram,
            float minStorTb, float minStorIo, int maxOvc)
        {
            var parts = new List<string>(8);
            if (minHosts > 0) parts.Add($">={minHosts} Hosts");
            if (minCpu > 0) parts.Add($">={minCpu} pCPU");
            if (minRam > 0) parts.Add($">={MsrHardwareSpecs.FormatCapacityGb(minRam)} RAM");
            if (minGpuCores > 0) parts.Add($">={minGpuCores} pGPU ({minGpuVram}G)");
            if (minStorTb > 0.01f) parts.Add($">={MsrHardwareSpecs.FormatStorageTb(minStorTb)} SAN");
            if (minStorIo > 0.01f) parts.Add($">={minStorIo:F0} GB/s");
            if (maxOvc > 0) parts.Add($"Cap <={maxOvc}:1");
            return string.Join(" · ", parts);
        }

        public static MsrContractSize PickSharedSizeForRank(int allowedTier, System.Random rng, bool preferCompact)
        {
            if (rng == null) rng = new System.Random();
            int roll = rng.Next(100);
            if (allowedTier <= 1)
            {
                // Strict T1 starter pacing: Low (75%) and Medium (25%) only — no High 16–28 VM swarms on Day 1
                if (preferCompact) return roll < 85 ? MsrContractSize.Low : MsrContractSize.Medium;
                return roll < 75 ? MsrContractSize.Low : MsrContractSize.Medium;
            }
            if (preferCompact)
                return roll < 55 ? MsrContractSize.Low : MsrContractSize.Medium;
            if (allowedTier == 2) return roll < 32 ? MsrContractSize.Low : (roll < 78 ? MsrContractSize.Medium : MsrContractSize.High);
            return roll < 20 ? MsrContractSize.Low : (roll < 58 ? MsrContractSize.Medium : MsrContractSize.High);
        }

        /// <summary>
        /// Populates a diverse board of 20 unique offers:
        ///   - 16 Shared-Group contracts (2 per Hosting Path across Low / Medium / High sizes)
        ///   - 4 Dedicated Group Private Cloud leases (exclusive full-Group hardware floors + autonomous VMs)
        /// </summary>
        public static List<MsrContractOffer> GenerateOfferBoard(
            MsrPathReputation[] reps,
            ref int nextOfferId,
            System.Random rng,
            HashSet<string> activeTitles = null)
        {
            if (rng == null) rng = new System.Random();
            var list = new List<MsrContractOffer>(20);

            var exclude = activeTitles != null
                ? new HashSet<string>(activeTitles, StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. 16 Shared-Group offers (2 distinct offers per Hosting Path, strictly within Dual-Gate unlocked tier)
            for (int p = 0; p < 8; p++)
            {
                var path = (MsrHostingPathKind)p;
                int allowedTier = MsrContractTierGate.GetMaxUnlockedTierForPath(path);

                int tierA = PickTierForRank(allowedTier, path, rng, preferEntry: false);
                MsrContractSize sizeA = PickSharedSizeForRank(allowedTier, rng, preferCompact: false);
                MsrContractOffer offerA = CreateOffer(path, tierA, nextOfferId++, rng, exclude, sizeA, preferLongTerm: false);
                list.Add(offerA);
                exclude.Add(offerA.Title);

                int tierB = PickSecondaryTierForRank(allowedTier, tierA, path, rng);
                MsrContractSize sizeB = PickSharedSizeForRank(allowedTier, rng, preferCompact: sizeA != MsrContractSize.Low);
                MsrContractOffer offerB = CreateOffer(path, tierB, nextOfferId++, rng, exclude, sizeB, preferLongTerm: true);
                if (offerA.Mode == MsrWorkloadMode.SlaContinuous &&
                    offerB.Mode == MsrWorkloadMode.SlaContinuous &&
                    offerB.DiurnalProfile == offerA.DiurnalProfile &&
                    rng.Next(100) < 55)
                {
                    offerB.DiurnalProfile = offerA.DiurnalProfile == MsrDiurnalProfile.DayPeak
                        ? MsrDiurnalProfile.OffPeak
                        : MsrDiurnalProfile.DayPeak;
                }
                list.Add(offerB);
                exclude.Add(offerB.Title);
            }

            // 2. Up to 4 Dedicated Group Private Cloud leases (strictly gated on Tier 2+ unlocked!)
            var pathOrder = new List<int> { 0, 1, 2, 3, 4, 5, 6, 7 };
            for (int i = pathOrder.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                int tmp = pathOrder[i]; pathOrder[i] = pathOrder[j]; pathOrder[j] = tmp;
            }
            int addedDedicated = 0;
            for (int d = 0; d < pathOrder.Count && addedDedicated < 4; d++)
            {
                var dPath = (MsrHostingPathKind)pathOrder[d];
                int dAllowed = MsrContractTierGate.GetMaxUnlockedTierForPath(dPath);
                if (dAllowed < 2) continue;
                int dTier = PickTierForRank(dAllowed, dPath, rng, preferEntry: false);
                dTier = Mathf.Clamp(Math.Max(2, dTier), 2, dAllowed);
                MsrContractOffer dedOffer = CreateOffer(dPath, dTier, nextOfferId++, rng, exclude, MsrContractSize.DedicatedGroup, preferLongTerm: true);
                list.Add(dedOffer);
                exclude.Add(dedOffer.Title);
                addedDedicated++;
            }

            return list;
        }

        public static int PickTierForRank(int maxAllowedTier, MsrHostingPathKind path, System.Random rng, bool preferEntry)
        {
            // Strictly enforce the Dual-Gate ceiling (zero unplayable T2+ leaks at Tier 1!)
            int maxTier = Mathf.Clamp(maxAllowedTier, 1, 4);
            if (maxTier <= 1) return 1;
            if (preferEntry) return rng.Next(Mathf.Min(2, maxTier)) + 1;

            // Weight toward current unlocked tier and one tier below so both starter rooms & upgraded clusters have strong options
            int roll = rng.Next(100);
            if (roll < 55) return maxTier;
            if (roll < 85) return Math.Max(1, maxTier - 1);
            return Math.Max(1, maxTier - 2);
        }

        private static int PickSecondaryTierForRank(int maxAllowedTier, int primaryTier, MsrHostingPathKind path, System.Random rng)
        {
            int maxTier = Mathf.Clamp(maxAllowedTier, 1, 4);
            if (maxTier <= 1) return 1;

            // At Tier 2+, pair a complementary tier so each path shows both approachable & high-tier jobs
            if (primaryTier == maxTier)
                return Math.Max(1, maxTier - (rng.Next(100) < 70 ? 1 : 2));
            return maxTier;
        }

        private static int GetRank(MsrPathReputation[] reps, MsrHostingPathKind path)
        {
            int idx = (int)path;
            if (reps == null || idx < 0 || idx >= reps.Length || reps[idx] == null) return 1;
            return reps[idx].Rank;
        }

        public static MsrContractOffer CreateOffer(
            MsrHostingPathKind path,
            int tier,
            int offerId,
            System.Random rng,
            HashSet<string> excludeTitles = null,
            MsrContractSize? forcedSize = null,
            bool? preferLongTerm = null)
        {
            if (rng == null) rng = new System.Random();
            MsrContractSize size = forcedSize ?? PickSharedSizeForRank(tier, rng, preferCompact: false);
            tier = size == MsrContractSize.DedicatedGroup ? Mathf.Clamp(Math.Max(2, tier), 2, 4) : Mathf.Clamp(tier, 1, 4);

            MsrContractBlueprint bp = MsrContractCatalog.PickBlueprint(path, tier, rng, excludeTitles);
            MsrFactionId faction = MsrFactionCatalog.ResolveFaction(bp.Faction, null, path);
            return BuildOfferFromBlueprint(bp, faction, tier, offerId, rng, size, preferLongTerm, termDaysOverride: 0);
        }

        public static MsrContractOffer CreateOfferFromBlueprint(
            MsrContractBlueprint bp,
            MsrFactionId factionOverride,
            MsrContractSize size,
            int offerId,
            System.Random rng,
            bool? preferLongTerm = null,
            int termDaysOverride = 0)
        {
            if (rng == null) rng = new System.Random();
            int tier = size == MsrContractSize.DedicatedGroup
                ? Mathf.Clamp(Math.Max(2, bp.Tier), 2, 4)
                : Mathf.Clamp(bp.Tier, 1, 4);
            MsrFactionId faction = factionOverride != MsrFactionId.None
                ? factionOverride
                : MsrFactionCatalog.ResolveFaction(bp.Faction, null, bp.Path);
            return BuildOfferFromBlueprint(bp, faction, tier, offerId, rng, size, preferLongTerm, termDaysOverride);
        }

        private static MsrContractOffer BuildOfferFromBlueprint(
            MsrContractBlueprint bp,
            MsrFactionId faction,
            int tier,
            int offerId,
            System.Random rng,
            MsrContractSize size,
            bool? preferLongTerm,
            int termDaysOverride)
        {
            MsrFactionDef factionDef = MsrFactionCatalog.Get(faction);
            string client = factionDef.DisplayName;
            MsrHostingPathKind path = bp.Path;
            bool isDedicated = size == MsrContractSize.DedicatedGroup;
            // Dedicated Group leases are always long-term private-cloud SLA commitments
            MsrWorkloadMode mode = isDedicated ? MsrWorkloadMode.SlaContinuous : bp.Mode;
            bool isBatch = mode == MsrWorkloadMode.BatchJob;

            // 1. Compute balanced Path+Tier baseline parameters
            int baseMinVms, baseStartVms, baseMaxVms;
            int baseCpu, baseRam;
            int baseGpuCores = 0;
            int baseGpuVram = 0;
            float baseVmStor, baseExtraMin = 0f, baseExtraStart = 0f, baseExtraMax = 0f;
            float baseIo, baseWan;
            int baseMinWanTier;
            bool basePin = false, baseBlackBox = false, baseZeroThrottle = false;
            float baseInitDl, baseExpDl, baseUpload = 0f;
            float baseWorkUnits = 0f;
            int baseRep;
            bool pathDefaultBatch = false;
            string fallbackPrefix;

            switch (path)
            {
                case MsrHostingPathKind.CloudVms:
                    baseMinVms = tier == 1 ? 2 : (tier == 2 ? 3 : (tier == 3 ? 4 : 6));
                    baseStartVms = baseMinVms + rng.Next(2);
                    baseMaxVms = baseStartVms + (tier == 1 ? 3 : (tier == 2 ? 4 : 6));
                    baseCpu = tier == 1 ? 4 : (tier == 2 ? 8 : (tier == 3 ? 12 : 16));
                    baseRam = tier == 1 ? 8 : (tier == 2 ? 16 : (tier == 3 ? 32 : 64));
                    baseVmStor = tier == 1 ? 1.0f : (tier == 2 ? 2.0f : (tier == 3 ? 4.0f : 8.0f));
                    baseIo = tier == 1 ? 0.4f : (tier == 2 ? 0.8f : (tier == 3 ? 1.5f : 3.0f));
                    baseWan = tier == 1 ? 0.25f : (tier == 2 ? 0.5f : (tier == 3 ? 1.0f : 2.0f));
                    baseExtraMin = 0f;
                    baseExtraStart = tier == 1 ? 2f : tier * 4f;
                    baseExtraMax = baseExtraStart + tier * 6f;
                    baseMinWanTier = 1;
                    baseInitDl = tier == 1 ? 3.5f : (tier == 2 ? 12f : (tier == 3 ? 38f : 110f));
                    baseExpDl = tier == 1 ? 1.5f : (tier == 2 ? 4.5f : (tier == 3 ? 12f : 30f));
                    baseRep = 20 * tier;
                    fallbackPrefix = "cloud-vm";
                    break;

                case MsrHostingPathKind.ScientificSims:
                    pathDefaultBatch = true;
                    baseMinVms = tier == 1 ? 2 : (tier == 2 ? 3 : (tier == 3 ? 4 : 6));
                    baseStartVms = baseMinVms;
                    baseMaxVms = baseMinVms;
                    baseCpu = tier == 1 ? 8 : (tier == 2 ? 12 : (tier == 3 ? 24 : 32));
                    baseRam = tier == 1 ? 16 : (tier == 2 ? 32 : (tier == 3 ? 64 : 128));
                    baseVmStor = tier == 1 ? 1.5f : (tier == 2 ? 3f : (tier == 3 ? 6f : 12f));
                    baseIo = tier == 1 ? 1.0f : (tier == 2 ? 2.0f : (tier == 3 ? 4.0f : 8.0f));
                    baseWan = 0.25f * tier;
                    baseMinWanTier = tier >= 3 ? 2 : 1;
                    baseInitDl = tier == 1 ? 24f : (tier == 2 ? 95f : (tier == 3 ? 340f : 1100f));
                    baseExpDl = tier == 1 ? 2.0f : (tier == 2 ? 6f : (tier == 3 ? 16f : 40f));
                    baseUpload = tier == 1 ? 14f : (tier == 2 ? 55f : (tier == 3 ? 195f : 640f));
                    baseWorkUnits = tier == 1 ? 680f : (tier == 2 ? 1320f : (tier == 3 ? 2600f : 4000f));
                    baseRep = 35 * tier;
                    fallbackPrefix = "sim-node";
                    break;

                case MsrHostingPathKind.ColdStorage:
                    baseMinVms = 1;
                    baseStartVms = tier >= 3 ? 2 : 1;
                    baseMaxVms = tier >= 3 ? 3 : 2;
                    baseCpu = tier == 1 ? 4 : (tier == 2 ? 8 : 12);
                    baseRam = tier == 1 ? 8 : (tier == 2 ? 16 : 32);
                    baseVmStor = tier == 1 ? 4f : (tier == 2 ? 12f : (tier == 3 ? 32f : 80f));
                    baseExtraMin = tier == 1 ? 48f : (tier == 2 ? 144f : (tier == 3 ? 384f : 960f));
                    baseExtraStart = tier == 1 ? 80f : (tier == 2 ? 240f : (tier == 3 ? 640f : 1600f));
                    baseExtraMax = tier == 1 ? 160f : (tier == 2 ? 480f : (tier == 3 ? 1280f : 3200f));
                    baseIo = tier == 1 ? 0.6f : (tier == 2 ? 1.5f : (tier == 3 ? 3f : 6f));
                    baseWan = tier == 1 ? 0.4f : (tier == 2 ? 1.0f : (tier == 3 ? 2.5f : 6f));
                    baseMinWanTier = 1;
                    baseInitDl = tier == 1 ? 10f : (tier == 2 ? 32f : (tier == 3 ? 100f : 280f));
                    baseExpDl = tier == 1 ? 2.5f : (tier == 2 ? 8f : (tier == 3 ? 25f : 60f));
                    baseRep = 22 * tier;
                    fallbackPrefix = "vault-idx";
                    break;

                case MsrHostingPathKind.AiTrainingHosting:
                    pathDefaultBatch = isBatch;
                    baseMinVms = tier <= 2 ? 2 : (tier == 3 ? 3 : 4);
                    baseStartVms = baseMinVms;
                    baseMaxVms = isBatch ? baseStartVms : baseStartVms + (tier <= 2 ? 2 : 4);
                    baseGpuCores = tier == 1 ? 8 : (tier == 2 ? 16 : (tier == 3 ? 32 : 64));
                    baseGpuVram = tier == 1 ? 12 : (tier == 2 ? 24 : (tier == 3 ? 48 : 96));
                    baseCpu = tier == 1 ? 8 : (tier == 2 ? 12 : (tier == 3 ? 16 : 32));
                    baseRam = tier == 1 ? 32 : (tier == 2 ? 48 : (tier == 3 ? 96 : 192));
                    baseVmStor = tier == 1 ? 8f : (tier == 2 ? 24f : (tier == 3 ? 64f : 160f));
                    baseExtraMin = isBatch
                        ? (tier == 1 ? 48f : (tier == 2 ? 144f : (tier == 3 ? 384f : 960f)))
                        : (tier == 1 ? 24f : (tier == 2 ? 72f : (tier == 3 ? 192f : 480f)));
                    baseExtraStart = isBatch
                        ? baseExtraMin
                        : (tier == 1 ? 40f : (tier == 2 ? 120f : (tier == 3 ? 320f : 800f)));
                    baseExtraMax = isBatch
                        ? baseExtraMin
                        : (tier == 1 ? 96f : (tier == 2 ? 288f : (tier == 3 ? 768f : 1920f)));
                    baseIo = tier == 1 ? 2.0f : (tier == 2 ? 3.5f : (tier == 3 ? 8.0f : 16.0f));
                    baseWan = isBatch ? 0.5f * tier : 1.0f * tier;
                    baseMinWanTier = tier >= 3 ? 2 : 1;
                    baseInitDl = isBatch
                        ? (tier == 1 ? 28f : (tier == 2 ? 105f : (tier == 3 ? 380f : 1250f)))
                        : (tier == 1 ? 10f : (tier == 2 ? 34f : (tier == 3 ? 110f : 300f)));
                    baseExpDl = tier == 1 ? 3f : (tier == 2 ? 10f : (tier == 3 ? 30f : 80f));
                    baseUpload = isBatch ? (tier == 1 ? 16f : (tier == 2 ? 60f : (tier == 3 ? 215f : 720f))) : 0f;
                    baseWorkUnits = isBatch ? (tier == 1 ? 720f : (tier == 2 ? 1400f : (tier == 3 ? 2750f : 4200f))) : 0f;
                    baseRep = 45 * tier;
                    fallbackPrefix = isBatch ? "ai-train" : "ai-infer";
                    break;

                case MsrHostingPathKind.FinancialTrading:
                    baseMinVms = tier <= 2 ? 2 : 3;
                    baseStartVms = baseMinVms;
                    baseMaxVms = baseStartVms + 2;
                    baseExtraMin = 2f * tier;
                    baseExtraStart = 2f * tier;
                    baseExtraMax = 6f * tier;
                    baseCpu = tier == 1 ? 8 : (tier == 2 ? 12 : (tier == 3 ? 24 : 32));
                    baseRam = tier == 1 ? 16 : (tier == 2 ? 32 : (tier == 3 ? 64 : 128));
                    baseVmStor = 1.5f * tier;
                    baseIo = 1.5f * tier;
                    baseWan = tier == 1 ? 0.8f : (tier == 2 ? 1.5f : (tier == 3 ? 4.0f : 10.0f));
                    baseMinWanTier = tier >= 3 ? 3 : 2;
                    basePin = true;
                    baseZeroThrottle = true;
                    baseInitDl = tier == 1 ? 4f : (tier == 2 ? 10f : (tier == 3 ? 32f : 80f));
                    baseExpDl = tier == 1 ? 2f : (tier == 2 ? 5f : (tier == 3 ? 14f : 32f));
                    baseRep = 40 * tier;
                    fallbackPrefix = "fin-core";
                    break;

                case MsrHostingPathKind.MediaEntertainment:
                    baseMinVms = 2;
                    baseStartVms = tier <= 2 ? 2 : 3;
                    baseMaxVms = baseStartVms + (tier <= 2 ? 3 : 5);
                    baseExtraMin = tier == 1 ? 8f : (tier == 2 ? 16f : (tier == 3 ? 48f : 120f));
                    baseExtraStart = baseExtraMin * 1.5f;
                    baseExtraMax = baseExtraMin * 3.0f;
                    baseCpu = tier == 1 ? 4 : (tier == 2 ? 8 : 16);
                    baseRam = tier == 1 ? 16 : (tier == 2 ? 24 : 48);
                    baseVmStor = 2f * tier;
                    baseIo = tier == 1 ? 2.0f : (tier == 2 ? 3.5f : (tier == 3 ? 7.5f : 15f));
                    baseWan = tier == 1 ? 2.0f : (tier == 2 ? 3.0f : (tier == 3 ? 7.5f : 20f));
                    baseMinWanTier = tier <= 2 ? 2 : 3;
                    baseInitDl = tier == 1 ? 14f : (tier == 2 ? 28f : (tier == 3 ? 85f : 240f));
                    baseExpDl = tier == 1 ? 4f : (tier == 2 ? 9f : (tier == 3 ? 25f : 65f));
                    baseRep = 30 * tier;
                    fallbackPrefix = "cdn-edge";
                    break;

                case MsrHostingPathKind.CadRendering:
                    pathDefaultBatch = true;
                    baseMinVms = tier == 1 ? 2 : (tier == 2 ? 3 : (tier == 3 ? 4 : 6));
                    baseStartVms = baseMinVms;
                    baseMaxVms = baseMinVms;
                    baseCpu = tier == 1 ? 4 : (tier == 2 ? 8 : (tier == 3 ? 12 : 16));
                    baseRam = tier == 1 ? 8 : (tier == 2 ? 16 : (tier == 3 ? 32 : 64));
                    baseGpuCores = tier == 1 ? 4 : (tier == 2 ? 8 : (tier == 3 ? 16 : 32));
                    baseGpuVram = tier == 1 ? 6 : (tier == 2 ? 12 : (tier == 3 ? 24 : 48));
                    baseVmStor = 1.5f * tier;
                    baseIo = 0.8f * tier;
                    baseWan = 0.35f * tier;
                    baseMinWanTier = 1;
                    baseInitDl = tier == 1 ? 20f : (tier == 2 ? 78f : (tier == 3 ? 285f : 920f));
                    baseExpDl = tier == 1 ? 2.0f : (tier == 2 ? 5f : (tier == 3 ? 14f : 35f));
                    baseUpload = tier == 1 ? 12f : (tier == 2 ? 46f : (tier == 3 ? 165f : 530f));
                    baseWorkUnits = tier == 1 ? 600f : (tier == 2 ? 1180f : (tier == 3 ? 2350f : 3650f));
                    baseRep = 35 * tier;
                    fallbackPrefix = "render-vm";
                    break;

                case MsrHostingPathKind.BlackBoxDefense:
                default:
                    baseMinVms = tier <= 2 ? 2 : 3;
                    baseStartVms = baseMinVms;
                    baseMaxVms = baseStartVms + (tier <= 2 ? 2 : 4);
                    baseExtraMin = tier * 4f;
                    baseExtraStart = tier * 6f;
                    baseExtraMax = tier * 14f;
                    baseCpu = tier == 1 ? 6 : (tier == 2 ? 12 : (tier == 3 ? 24 : 32));
                    baseRam = tier == 1 ? 16 : (tier == 2 ? 32 : (tier == 3 ? 64 : 128));
                    baseGpuCores = tier >= 3 ? (tier == 3 ? 16 : 32) : 0;
                    baseGpuVram = tier >= 3 ? (tier == 3 ? 24 : 48) : 0;
                    baseVmStor = 2f * tier;
                    baseIo = 1.2f * tier;
                    baseWan = 0.5f * tier;
                    baseMinWanTier = tier >= 3 ? 2 : 1;
                    basePin = true;
                    baseBlackBox = true;
                    baseZeroThrottle = tier >= 3;
                    baseInitDl = tier == 1 ? 5.5f : (tier == 2 ? 18f : (tier == 3 ? 55f : 150f));
                    baseExpDl = tier == 1 ? 2.5f : (tier == 2 ? 7f : (tier == 3 ? 20f : 50f));
                    baseRep = 50 * tier;
                    fallbackPrefix = "enclave-vm";
                    break;
            }

            // 2. Apply blueprint mechanical shape & specialty multipliers
            int rawMinVms = Math.Max(1, Mathf.RoundToInt(baseMinVms * bp.VmCountMul));
            int rawStartVms = Math.Max(rawMinVms, Mathf.RoundToInt(baseStartVms * bp.VmCountMul));
            int rawMaxVms;
            if (isBatch)
            {
                rawMinVms = rawStartVms;
                rawMaxVms = rawStartVms;
            }
            else
            {
                int baseHeadroom = Math.Max(2, baseMaxVms - baseStartVms);
                int scaledHeadroom = Math.Max(1, Mathf.RoundToInt(baseHeadroom * bp.MaxScaleMul));
                rawMaxVms = rawStartVms + scaledHeadroom;
            }

            int vCpu = RoundEven(baseCpu * bp.CpuMul, minVal: 2);
            int vRam = RoundMultiple(baseRam * bp.RamMul, step: 4, minVal: 4);

            int vGpuCores = baseGpuCores > 0
                ? RoundEven(baseGpuCores * bp.GpuMul, 2)
                : (bp.AddGpuBaseCores > 0 ? RoundEven(bp.AddGpuBaseCores, 2) : 0);

            int vGpuVram = 0;
            if (vGpuCores > 0)
            {
                if (baseGpuVram > 0 && baseGpuCores > 0)
                    vGpuVram = RoundMultiple(baseGpuVram * bp.GpuMul, step: 4, minVal: 4);
                else
                    vGpuVram = Math.Min(96, RoundMultiple(vGpuCores * 1.5f, step: 4, minVal: 4));
            }

            float vStor = RoundStorage(baseVmStor * bp.StorageMul, minVal: 0.5f);
            float extraMin = RoundStorage(baseExtraMin * bp.StorageMul, minVal: 0f);
            float extraStart = RoundStorage(baseExtraStart * bp.StorageMul, minVal: extraMin);
            float extraMax;
            if (isBatch)
            {
                extraMin = extraStart;
                extraMax = extraStart;
            }
            else
            {
                float extraSpan = Math.Max(0f, baseExtraMax - baseExtraStart);
                if (!pathDefaultBatch && extraSpan < 0.5f && extraStart > 0.5f)
                    extraSpan = extraStart * 1.2f;
                else if (pathDefaultBatch && extraStart < 0.5f)
                {
                    extraStart = RoundStorage(tier * 4f * bp.StorageMul, minVal: 2f);
                    extraSpan = extraStart * 1.5f;
                }
                extraMax = RoundStorage(extraStart + extraSpan * bp.MaxScaleMul, minVal: extraStart);
            }

            float vIo = Math.Max(0.2f, Mathf.Round(baseIo * bp.IoMul * 10f) * 0.1f);
            float vWan = Math.Max(0.15f, Mathf.Round(baseWan * bp.WanMul * 20f) * 0.05f);

            int minWanTier = Math.Max(baseMinWanTier, bp.ExtraMinWanTier);
            bool reqBlackBox = baseBlackBox || bp.RequireBlackBox;
            bool reqPin = basePin || bp.RequirePin || reqBlackBox;
            bool zeroThrottle = baseZeroThrottle || bp.RequireZeroThrottle;

            // Mode conversion when a specialty contract flips Batch <-> SLA relative to path default
            if (isBatch && !pathDefaultBatch)
            {
                baseWorkUnits = tier == 1 ? 620f : (tier == 2 ? 1240f : (tier == 3 ? 2450f : 3800f));
                baseUpload = tier == 1 ? 14f : (tier == 2 ? 52f : (tier == 3 ? 185f : 590f));
                baseInitDl = tier == 1 ? 22f : (tier == 2 ? 88f : (tier == 3 ? 310f : 980f));
            }

            // 3. Apply Contract Size (Low: 3-8 VMs | Medium: 8-16 VMs | High: 16-36 VMs | Dedicated Group: Exclusive Multi-Rack Hall)
            int minVms = rawMinVms;
            int startVms = rawStartVms;
            int maxVms = rawMaxVms;
            int minGrpHosts = 0, minGrpCpu = 0, minGrpRam = 0, minGrpGpuCores = 0, minGrpGpuVram = 0, maxGrpOvc = 0;
            float minGrpStorTb = 0f, minGrpStorIo = 0f;
            float dedicatedWanBudget = 0f;
            string finalTitle = bp.Title;
            float sizeRepMul = 1.0f;
            float sizeDlMul = 1.0f;

            if (size == MsrContractSize.Low)
            {
                if (isBatch)
                {
                    startVms = Mathf.Clamp(rawStartVms, 3, 6);
                    minVms = startVms;
                    maxVms = startVms;
                }
                else
                {
                    startVms = Mathf.Clamp(rawStartVms, 3, 5);
                    minVms = Mathf.Clamp(rawMinVms, 2, startVms);
                    maxVms = Mathf.Clamp(Math.Max(rawMaxVms, startVms + 2), startVms + 1, 8);
                }
            }
            else if (size == MsrContractSize.Medium)
            {
                if (isBatch)
                {
                    startVms = Mathf.Clamp(Mathf.RoundToInt(rawStartVms * 2.0f), 8, 12);
                    minVms = startVms;
                    maxVms = startVms;
                }
                else
                {
                    startVms = Mathf.Clamp(Mathf.RoundToInt(rawStartVms * 2.1f), 8, 11);
                    minVms = Mathf.Clamp(startVms - 2, 6, startVms);
                    maxVms = Mathf.Clamp(startVms + 4, 12, 16);
                }
                extraMin = RoundStorage(extraMin * 1.75f, 0f);
                extraStart = RoundStorage(extraStart * 1.75f, extraMin);
                extraMax = RoundStorage(extraMax * 1.75f, extraStart);
                sizeRepMul = 1.40f;
                sizeDlMul = 1.60f;
            }
            else if (size == MsrContractSize.High)
            {
                // High shared contracts scale into genuinely large multi-rack / blade-hall fleets at T3-T4
                int highMinStart = tier <= 2 ? 16 : (tier == 3 ? 20 : 24);
                int highMaxStart = tier <= 2 ? 20 : (tier == 3 ? 24 : 28);
                int highMaxCap   = tier <= 2 ? 28 : (tier == 3 ? 32 : 36);
                float highScale  = tier <= 2 ? 3.5f : (tier == 3 ? 4.4f : 5.2f);
                if (isBatch)
                {
                    startVms = Mathf.Clamp(Mathf.RoundToInt(rawStartVms * (highScale * 0.90f)), highMinStart, highMaxStart);
                    minVms = startVms;
                    maxVms = startVms;
                }
                else
                {
                    startVms = Mathf.Clamp(Mathf.RoundToInt(rawStartVms * highScale), highMinStart, highMaxStart);
                    minVms = Mathf.Clamp(startVms - 4, Math.Max(12, highMinStart - 4), startVms);
                    maxVms = Mathf.Clamp(startVms + 7, highMaxStart + 2, highMaxCap);
                }
                float highSanMul = tier <= 2 ? 3.0f : (tier == 3 ? 3.8f : 4.6f);
                extraMin = RoundStorage(extraMin * highSanMul, 0f);
                extraStart = RoundStorage(extraStart * highSanMul, extraMin);
                extraMax = RoundStorage(extraMax * highSanMul, extraStart);
                sizeRepMul = 1.85f;
                sizeDlMul = 2.40f;
            }
            else // DedicatedGroup — Exclusive Multi-Rack / Blade-Hall Private Cloud Lease!
            {
                if (finalTitle.IndexOf("Dedicated", StringComparison.OrdinalIgnoreCase) < 0 &&
                    finalTitle.IndexOf("Cluster", StringComparison.OrdinalIgnoreCase) < 0)
                    finalTitle += " (Dedicated Cluster)";

                bool storHeavy = path == MsrHostingPathKind.ColdStorage || path == MsrHostingPathKind.AiTrainingHosting;
                bool lightCompute = path == MsrHostingPathKind.ColdStorage;

                // Scaled for real multi-rack / 4U Blade Hall builds:
                //   T2: ~2-3 racks (or 1 Blade S1 enclosure)
                //   T3: ~3-4 racks (or 1.5 Blade H2 enclosures)
                //   T4: ~4-6 racks (or 2 Blade H2 enclosures)
                minGrpHosts = lightCompute
                    ? (tier == 1 ? 3 : (tier == 2 ? 4 : (tier == 3 ? 6 : 8)))
                    : (tier == 1 ? 4 : (tier == 2 ? 6 : (tier == 3 ? 8 : 12)));

                int baseGrpCpu = tier == 1 ? 48 : (tier == 2 ? 160 : (tier == 3 ? 448 : 1152));
                int baseGrpRam = tier == 1 ? 384 : (tier == 2 ? 1280 : (tier == 3 ? 3584 : 9216));
                minGrpCpu = RoundMultiple(lightCompute ? baseGrpCpu * 0.40f : baseGrpCpu, 16, 32);
                minGrpRam = RoundMultiple(lightCompute ? baseGrpRam * 0.45f : baseGrpRam, 64, 128);

                if (vGpuCores > 0)
                {
                    int baseGrpGpuCores = tier == 1 ? 64 : (tier == 2 ? 192 : (tier == 3 ? 512 : 1152));
                    int baseGrpVr = tier == 1 ? 96 : (tier == 2 ? 288 : (tier == 3 ? 768 : 1728));
                    minGrpGpuCores = Math.Max(baseGrpGpuCores, RoundEven(vGpuCores * 4.0f, 8));
                    minGrpGpuVram = Math.Max(baseGrpVr, RoundMultiple(vGpuVram * 4.0f, 16, 48));
                }

                minGrpStorTb = storHeavy
                    ? (tier == 1 ? 160f : (tier == 2 ? 768f : (tier == 3 ? 2560f : 8000f)))
                    : (tier == 1 ? 64f  : (tier == 2 ? 256f : (tier == 3 ? 896f  : 2880f)));
                minGrpStorIo = storHeavy
                    ? (tier == 1 ? 12f : (tier == 2 ? 44f : (tier == 3 ? 112f : 280f)))
                    : (tier == 1 ? 8f  : (tier == 2 ? 28f : (tier == 3 ? 72f  : 180f)));

                maxGrpOvc = (zeroThrottle || path == MsrHostingPathKind.ScientificSims) ? (zeroThrottle ? 1 : 2)
                          : (path == MsrHostingPathKind.AiTrainingHosting || path == MsrHostingPathKind.CadRendering || path == MsrHostingPathKind.BlackBoxDefense) ? 2
                          : (path == MsrHostingPathKind.ColdStorage) ? 6
                          : 4;

                // Ensure single-VM templates fit cleanly onto one average host in the leased cluster
                int avgHostRam = Math.Max(32, minGrpRam / minGrpHosts);
                int avgHostVcpu = Math.Max(8, (minGrpCpu * maxGrpOvc) / minGrpHosts);
                vRam = Math.Min(vRam, RoundMultiple(avgHostRam * 0.48f, 4, 8));
                vCpu = Math.Min(vCpu, RoundEven(avgHostVcpu * 0.45f, 2));
                if (vGpuCores > 0)
                {
                    int avgHostGpu = minGrpGpuCores / minGrpHosts;
                    int avgHostVr = minGrpGpuVram / minGrpHosts;
                    vGpuCores = Math.Min(vGpuCores, Math.Max(4, RoundEven(avgHostGpu * 0.65f, 2)));
                    vGpuVram = Math.Min(vGpuVram, Math.Max(8, RoundMultiple(avgHostVr * 0.65f, 4, 8)));
                }

                // Autonomous VM count envelope calibrated safely inside ~78% of the minimum hardware floor
                int maxByRam = Math.Max(8, Mathf.FloorToInt((minGrpRam * 0.78f) / Math.Max(8, vRam * 0.90f)));
                int maxByCpu = Math.Max(8, Mathf.FloorToInt((minGrpCpu * maxGrpOvc * 0.78f) / Math.Max(2, vCpu * 0.85f)));
                int maxByGpu = vGpuCores > 0
                    ? Math.Max(6, Mathf.FloorToInt((minGrpGpuCores * 0.82f) / Math.Max(4, vGpuCores)) * 2) // ~half of roles are GPU workers
                    : 54;
                int safeCap = Math.Min(54, Math.Min(maxByRam, Math.Min(maxByCpu, maxByGpu)));

                maxVms = Mathf.Clamp(18 + tier * 9, 16, Math.Max(16, safeCap));
                startVms = Mathf.Clamp(Mathf.RoundToInt(maxVms * 0.58f), 8, Math.Max(8, maxVms - 4));
                minVms = Mathf.Clamp(Mathf.RoundToInt(maxVms * 0.35f), 4, Math.Max(4, startVms - 2));

                // Clamp per-VM SAN I/O and WAN so dynamic peak bursts stay realistic inside the contracted floor
                vIo = Math.Min(vIo, Math.Max(0.2f, Mathf.Round((minGrpStorIo * 0.75f / Math.Max(1, maxVms)) * 10f) * 0.1f));
                dedicatedWanBudget = tier == 1 ? 2.0f : (tier == 2 ? 10.0f : (tier == 3 ? 45.0f : 160.0f));
                vWan = Math.Min(vWan, Math.Max(0.10f, Mathf.Round((dedicatedWanBudget / Math.Max(1, maxVms)) * 20f) * 0.05f));

                // Autonomous SAN dataset envelope (20%..72% of contracted SAN floor, leaving space for VM OS disks)
                vStor = Math.Min(vStor, RoundStorage((minGrpStorTb * 0.18f) / Math.Max(1, maxVms), 0.5f));
                extraMin = RoundStorage(minGrpStorTb * 0.22f, 4f);
                extraStart = RoundStorage(minGrpStorTb * 0.44f, extraMin);
                extraMax = RoundStorage(minGrpStorTb * 0.72f, extraStart);

                sizeRepMul = 2.40f;
                sizeDlMul = 2.60f;
            }

            // Keep Shared Medium/High WAN & I/O realistic so a 28-VM contract doesn't demand 28x WAN cards
            if (!isDedicated && (size == MsrContractSize.Medium || size == MsrContractSize.High))
            {
                float sharedWanBudget = tier == 1 ? 1.8f : (tier == 2 ? 8.5f : (tier == 3 ? 34f : 120f));
                if (vWan * startVms > sharedWanBudget)
                    vWan = Math.Max(0.10f, Mathf.Round((sharedWanBudget / Math.Max(1, startVms)) * 20f) * 0.05f);
            }

            // 4. Hardware-Footprint Anchored Hourly Valuation (~8-hour rack payback, strictly monotonic T1 < T2 < T3 < T4)
            float anchoredHourlyCrHr;
            if (isDedicated)
            {
                anchoredHourlyCrHr = ComputeAnchoredHourlyRateCrHr(
                    path, tier, size, isBatch,
                    committedPcpu: minGrpCpu,
                    committedRamGb: minGrpRam,
                    committedGpuCores: minGrpGpuCores,
                    committedGpuVramGb: minGrpGpuVram,
                    committedSanTb: minGrpStorTb,
                    committedSanIoGbps: minGrpStorIo,
                    committedWanGbps: dedicatedWanBudget * 0.65f,
                    minWanTier: minWanTier,
                    reqPin: reqPin,
                    reqBlackBox: reqBlackBox,
                    zeroThrottle: zeroThrottle,
                    blueprintPayoutMul: bp.PayoutMul);
            }
            else
            {
                // Sum the exact microservice role fleet that will actually spawn for startVms
                int aggCpu = 0, aggRam = 0, aggGpu = 0, aggVram = 0;
                float aggStor = extraStart, aggIo = 0f, aggWan = 0f;
                for (int i = 0; i < startVms; i++)
                {
                    MsrVmSpec s = ComputeVmSpecForSlot(
                        path, finalTitle, i, startVms,
                        vCpu, vRam, vGpuCores, vGpuVram, vStor, vIo, vWan);
                    aggCpu += s.CpuCores;
                    aggRam += s.RamGb;
                    aggGpu += s.GpuCores;
                    aggVram += s.GpuVramGb;
                    aggStor += s.StorageTb;
                    aggIo += s.StorageIoGbps;
                    aggWan += s.WanGbps;
                }
                float expectedOvc = ResolveExpectedOvercommitForPricing(path, isBatch, zeroThrottle);
                anchoredHourlyCrHr = ComputeAnchoredHourlyRateCrHr(
                    path, tier, size, isBatch,
                    committedPcpu: aggCpu / expectedOvc,
                    committedRamGb: aggRam,
                    committedGpuCores: aggGpu,
                    committedGpuVramGb: aggVram,
                    committedSanTb: aggStor,
                    committedSanIoGbps: aggIo,
                    committedWanGbps: aggWan,
                    minWanTier: minWanTier,
                    reqPin: reqPin,
                    reqBlackBox: reqBlackBox,
                    zeroThrottle: zeroThrottle,
                    blueprintPayoutMul: bp.PayoutMul);
            }

            float workUnits = 0f, deadline = 0f, deadlineMargin = 1.35f, uploadGb = 0f, initDlGb;
            bool forbidInterruptions = false;
            int finalPayout;
            if (isBatch)
            {
                float minWork = tier == 1 ? 540f : (tier == 2 ? 1080f : (tier == 3 ? 2100f : 3300f));
                float maxWork = tier == 1 ? 900f : (tier == 2 ? 1740f : (tier == 3 ? 3480f : 5400f));
                float sizeWorkMul = size == MsrContractSize.High ? 1.25f : (size == MsrContractSize.Medium ? 1.12f : 1.0f);
                float baseCalibratedWork = Mathf.Clamp(Mathf.Round(baseWorkUnits * bp.BatchDurationMul * sizeWorkMul), minWork, maxWork);
                workUnits = Mathf.Max(60f, Mathf.Round(baseCalibratedWork * MsrDifficultyProfile.BatchDurationMult));

                float batchSizeDl = size == MsrContractSize.High ? 1.45f : (size == MsrContractSize.Medium ? 1.22f : 1.0f);
                float minIngest = tier == 1 ? 18f : (tier == 2 ? 70f : (tier == 3 ? 260f : 850f));
                float maxIngest = tier == 1 ? 42f : (tier == 2 ? 165f : (tier == 3 ? 600f : 2000f));
                float minUpload = tier == 1 ? 10f : (tier == 2 ? 40f : (tier == 3 ? 150f : 480f));
                float maxUpload = tier == 1 ? 24f : (tier == 2 ? 95f : (tier == 3 ? 340f : 1150f));

                initDlGb = Mathf.Clamp(Mathf.Round(baseInitDl * (0.75f + 0.25f * Math.Min(2.0f, bp.StorageMul)) * batchSizeDl * 2f) * 0.5f, minIngest, maxIngest);
                uploadGb = Mathf.Clamp(Mathf.Round(baseUpload * (0.75f + 0.25f * Math.Min(2.0f, bp.StorageMul)) * batchSizeDl * 2f) * 0.5f, minUpload, maxUpload);

                float roll = (float)rng.NextDouble();
                deadlineMargin = tier == 1 ? 1.36f + roll * 0.04f
                               : (tier == 2 ? 1.32f + roll * 0.06f
                               : (tier == 3 ? 1.28f + roll * 0.07f
                               : 1.25f + roll * 0.05f));

                forbidInterruptions = tier >= 2 && (zeroThrottle || reqBlackBox ||
                    (tier == 2 && rng.NextDouble() < 0.25) ||
                    (tier == 3 && rng.NextDouble() < 0.40) ||
                    (tier == 4 && rng.NextDouble() < 0.60));

                float estStartIo = Math.Max(1.0f, startVms * vIo * 0.90f);
                // Deadline tracks difficulty-scaled workUnits so margins remain fair, while base payout uses Normal baseline
                MsrBatchDeadlineBreakdown bd = MsrComputePhysics.ComputeBatchDeadlineBreakdown(
                    tier, minWanTier, initDlGb, workUnits, uploadGb, estStartIo, deadlineMargin);
                MsrBatchDeadlineBreakdown bdBase = MsrComputePhysics.ComputeBatchDeadlineBreakdown(
                    tier, minWanTier, initDlGb, baseCalibratedWork, uploadGb, estStartIo, deadlineMargin);
                deadline = bd.CalibratedDeadlineSec;
                finalPayout = Math.Max(20, Mathf.RoundToInt(
                    anchoredHourlyCrHr * (bdBase.IdealTotalSec / 3600f) * 1.16f * (forbidInterruptions ? 1.10f : 1.0f)));
            }
            else
            {
                initDlGb = Math.Max(2.0f, Mathf.Round(baseInitDl * (0.7f + 0.3f * Math.Min(2.0f, bp.StorageMul)) * sizeDlMul * 2f) * 0.5f);
                finalPayout = Math.Max(8, Mathf.RoundToInt(anchoredHourlyCrHr));
            }
            float expDlGb = (isBatch || isDedicated) ? 0f : Math.Max(1.0f, Mathf.Round(baseExpDl * 2f) * 0.5f);
            int finalRep = Math.Max(15, Mathf.RoundToInt(baseRep * (0.75f + 0.25f * bp.PayoutMul) * sizeRepMul));
            int termDays = isBatch
                ? 0
                : (termDaysOverride > 0
                    ? MsrCalendarAndMarketMath.ClampTermDays(termDaysOverride)
                    : MsrCalendarAndMarketMath.RollTermDays(tier, isDedicated, preferLongTerm ?? (rng.Next(2) == 1), rng));
            MsrBillingCadence cadence = isBatch
                ? MsrBillingCadence.Daily
                : MsrCalendarAndMarketMath.ResolveBillingCadence(termDays);

            return new MsrContractOffer
            {
                OfferId = offerId,
                BlueprintId = bp.Id,
                Faction = faction,
                ClientName = client,
                Title = finalTitle,
                VmPrefix = !string.IsNullOrWhiteSpace(factionDef.Slug) ? factionDef.Slug : fallbackPrefix,
                StoryBrief = bp.StoryBrief,
                Path = path,
                Mode = mode,
                Tier = tier,
                Size = size,
                DiurnalProfile = MsrLivingVmSim.PickDiurnalProfileFromRoll(path, mode, (float)rng.NextDouble()),
                MinGroupComputeHosts = minGrpHosts,
                MinGroupCpuCores = minGrpCpu,
                MinGroupRamGb = minGrpRam,
                MinGroupGpuCores = minGrpGpuCores,
                MinGroupGpuVramGb = minGrpGpuVram,
                MinGroupStorageTb = minGrpStorTb,
                MinGroupStorageIoGbps = minGrpStorIo,
                MaxGroupOvercommitRatio = maxGrpOvc,
                MinVms = minVms,
                StartVms = startVms,
                MaxVms = maxVms,
                MinExtraStorageTb = extraMin,
                StartExtraStorageTb = extraStart,
                MaxExtraStorageTb = extraMax,
                VmCpuCores = vCpu,
                VmRamGb = vRam,
                VmGpuCores = vGpuCores,
                VmGpuVramGb = vGpuVram,
                VmStorageTb = vStor,
                VmStorageIoGbps = vIo,
                VmWanGbps = vWan,
                MinWanTier = minWanTier,
                RequiresPinFirewall = reqPin,
                RequiresBlackBoxL2 = reqBlackBox,
                StrictZeroThrottle = zeroThrottle,
                InitialDownloadGb = initDlGb,
                ExpansionVmDownloadGb = expDlGb,
                UploadResultGb = uploadGb,
                BatchComputeWorkUnits = workUnits,
                BatchDeadlineSeconds = deadline,
                BatchForbidInterruptions = forbidInterruptions,
                BatchDeadlineMargin = deadlineMargin,
                PayoutPerCycle = finalPayout,
                ReputationReward = finalRep,
                TermDays = termDays,
                BillingCadence = cadence
            };
        }

        private static int RoundEven(float value, int minVal)
        {
            int v = Mathf.RoundToInt(value * 0.5f) * 2;
            return Math.Max(minVal, v);
        }

        private static int RoundMultiple(float value, int step, int minVal)
        {
            int v = Mathf.RoundToInt(value / step) * step;
            return Math.Max(minVal, v);
        }

        private static float RoundHalf(float value)
        {
            return value >= 20f ? Mathf.Round(value) : Mathf.Round(value * 2f) * 0.5f;
        }

        private static float RoundStorage(float value, float minVal)
        {
            float rounded = value >= 16f ? Mathf.Round(value) : Mathf.Round(value * 2f) * 0.5f;
            return Math.Max(minVal, rounded);
        }

        /// <summary>
        /// Generates a realistic Scale-Up or Scale-Down Change Order strictly inside the Contract's
        /// declared [MinVms..MaxVms] and [MinExtraStorageTb..MaxExtraStorageTb] bounds.
        /// </summary>
        public static MsrChangeOrder TryGenerateChangeOrder(MsrActiveContract c, int orderId, System.Random rng)
        {
            if (c == null || !c.CanScale || c.Phase != MsrContractPhase.Running) return null;
            if (rng == null) rng = new System.Random();

            int curVms = c.ActiveVmCount;
            int roomUpVms = Math.Max(0, c.MaxVms - curVms);
            int roomDownVms = Math.Max(0, curVms - c.MinVms);

            float roomUpTb = Math.Max(0f, c.MaxExtraStorageTb - c.CurrentExtraStorageTb);
            float roomDownTb = Math.Max(0f, c.CurrentExtraStorageTb - c.MinExtraStorageTb);

            bool canUp = roomUpVms > 0 || roomUpTb >= 1f;
            bool canDown = roomDownVms > 0 || roomDownTb >= 1f;
            if (!canUp && !canDown) return null;

            // Favor growth (68% scale-up when possible, 32% scale-down when above min)
            bool chooseUp = canUp && (!canDown || rng.Next(100) < 68);

            int dVms = 0;
            float dTb = 0f;
            if (chooseUp)
            {
                if (roomUpVms > 0)
                    dVms = rng.Next(1, Math.Min(2, roomUpVms) + 1);
                if (roomUpTb >= 1f && (dVms == 0 || rng.Next(100) < 55))
                {
                    float step = Math.Max(2f, Mathf.Round(c.MaxExtraStorageTb * 0.25f));
                    dTb = Mathf.Min(roomUpTb, step);
                    dTb = Mathf.Round(dTb * 2f) * 0.5f;
                }
            }
            else
            {
                if (roomDownVms > 0)
                    dVms = -rng.Next(1, Math.Min(2, roomDownVms) + 1);
                if (roomDownTb >= 1f && (dVms == 0 || rng.Next(100) < 50))
                {
                    float step = Math.Max(2f, Mathf.Round(c.MaxExtraStorageTb * 0.25f));
                    dTb = -Mathf.Min(roomDownTb, step);
                    dTb = Mathf.Round(dTb * 2f) * 0.5f;
                }
            }

            if (dVms == 0 && Math.Abs(dTb) < 0.5f) return null;

            // Scale payout proportionally to normalized VM & Storage fraction (so massive PB vaults don't explode payouts)
            float vmFrac = dVms / Math.Max(1f, c.MinVms);
            float baseStorageTb = Math.Max(4f, c.MinVms * c.VmStorageTb + c.MinExtraStorageTb);
            float storageFrac = dTb / baseStorageTb;
            float vmWeight = c.Path == MsrHostingPathKind.ColdStorage ? 0.35f : 0.72f;
            float storWeight = c.Path == MsrHostingPathKind.ColdStorage ? 0.65f : 0.40f;
            int dPayout = Mathf.RoundToInt(c.BasePayoutPerCycle * (vmFrac * vmWeight + storageFrac * storWeight));
            if (chooseUp && dPayout < 4) dPayout = 4;
            if (!chooseUp && dPayout > -3) dPayout = -3;
            // Never let payout drop below 40% of base payout
            if (c.CurrentPayoutPerCycle + dPayout < Mathf.RoundToInt(c.BasePayoutPerCycle * 0.4f))
                dPayout = Mathf.RoundToInt(c.BasePayoutPerCycle * 0.4f) - c.CurrentPayoutPerCycle;

            string parts = string.Empty;
            if (dVms != 0) parts += $"{(dVms > 0 ? "+" : "")}{dVms} VM{(Math.Abs(dVms) == 1 ? "" : "s")}";
            if (Math.Abs(dTb) >= 0.5f)
            {
                if (parts.Length > 0) parts += " & ";
                parts += $"{(dTb > 0 ? "+" : "-")}{MsrHardwareSpecs.FormatStorageTb(Math.Abs(dTb))} SAN";
            }

            string reason = chooseUp
                ? $"Client demand growth: {parts}"
                : $"Off-peak right-sizing: {parts}";

            // Hybrid scaling policy:
            // - Scale-Up requests stay open indefinitely (0 = no expiry) so players can print/build hardware at Stationeers pace.
            // - Scale-Down notices give a 10-minute window then automatically release unneeded VMs/SAN (prevents payout cheese).
            float windowSec = chooseUp ? 0f : 600f;

            return new MsrChangeOrder
            {
                OrderId = orderId,
                DeltaVms = dVms,
                DeltaExtraStorageTb = dTb,
                DeltaPayoutPerCycle = dPayout,
                TotalWindowSeconds = windowSec,
                ExpiresInSeconds = windowSec,
                Reason = reason
            };
        }

        // =====================================================================
        // HARDWARE-FOOTPRINT ANCHORED CONTRACT VALUATION (~8-HOUR RACK PAYBACK)
        // =====================================================================
        // Physical unit base rates (Cr/hr @ T1 = 1.00x) grounded in electronics.xml ore/alloy CapEx / 8h.
        // Tier Silicon multiplier is strictly monotonic (T1 < T2 < T3 < T4) so higher-tier contracts
        // ALWAYS out-earn lower-tier contracts per core/GB/TB (zero downward tier arbitrage).
        public const float RatePerPcpuCrHr     = 1.25f;
        public const float RatePerRamGbCrHr    = 0.22f;
        public const float RatePerGpuCoreCrHr  = 1.15f;
        public const float RatePerGpuVramCrHr  = 0.32f;
        public const float RatePerSanTbCrHr    = 0.48f;
        public const float RatePerSanIoCrHr    = 2.10f;
        public const float RatePerWanGbpsCrHr  = 1.20f;

        public static float ResolveExpectedOvercommitForPricing(
            MsrHostingPathKind path, bool isBatch, bool strictZeroThrottle)
        {
            if (isBatch || strictZeroThrottle ||
                path == MsrHostingPathKind.FinancialTrading ||
                path == MsrHostingPathKind.BlackBoxDefense)
                return 1.00f;
            if (path == MsrHostingPathKind.ScientificSims ||
                path == MsrHostingPathKind.AiTrainingHosting ||
                path == MsrHostingPathKind.CadRendering)
                return 1.35f;
            return 1.75f;
        }

        public static float GetTierSiliconRateMultiplier(int tier)
        {
            switch (tier)
            {
                case 1:  return 1.00f;
                case 2:  return 1.04f;
                case 3:  return 1.08f;
                default: return 1.12f;
            }
        }

        /// <summary>
        /// Computes a contract's base nominal hourly rate (Cr/hr at 1.00x Market / 1.00x Rep / Normal)
        /// directly from its committed physical hardware footprint + operational risk &amp; scale margins.
        /// Guarantees small hardware can never overpay and higher tiers / bigger halls scale cleanly.
        /// </summary>
        public static float ComputeAnchoredHourlyRateCrHr(
            MsrHostingPathKind path,
            int tier,
            MsrContractSize size,
            bool isBatch,
            float committedPcpu,
            float committedRamGb,
            float committedGpuCores,
            float committedGpuVramGb,
            float committedSanTb,
            float committedSanIoGbps,
            float committedWanGbps,
            int minWanTier,
            bool reqPin,
            bool reqBlackBox,
            bool zeroThrottle,
            float blueprintPayoutMul = 1.0f)
        {
            // Gentle bulk-archive volume tiering past 250 TB (keeps 8,000 TB vaults proportional to 12-host compute halls)
            float safeTb = Math.Max(0f, committedSanTb);
            float effectiveSanTb = safeTb <= 250f ? safeTb : (250f + (safeTb - 250f) * 0.65f);

            float rawHardware = Math.Max(0f, committedPcpu)      * RatePerPcpuCrHr
                              + Math.Max(0f, committedRamGb)     * RatePerRamGbCrHr
                              + Math.Max(0f, committedGpuCores)  * RatePerGpuCoreCrHr
                              + Math.Max(0f, committedGpuVramGb) * RatePerGpuVramCrHr
                              + effectiveSanTb                   * RatePerSanTbCrHr
                              + Math.Max(0f, committedSanIoGbps) * RatePerSanIoCrHr
                              + Math.Max(0f, committedWanGbps)   * RatePerWanGbpsCrHr;

            // Modest per-contract onboarding/ops stipend (helps starter T1 rooms without inflating giant T4 racks)
            float opsStipend = tier <= 1 ? 12f : (tier == 2 ? 20f : (tier == 3 ? 32f : 50f));
            float wanTierStipend = minWanTier >= 4 ? 36f
                                 : minWanTier == 3 ? 14f
                                 : minWanTier == 2 ? 5f
                                 : 0f;

            float tierMul = GetTierSiliconRateMultiplier(tier);

            // Additive operational security & strict-SLA risk premium (bounded <= +32%)
            float riskPremium = 1.00f;
            if (reqBlackBox) riskPremium += 0.16f;
            else if (reqPin) riskPremium += 0.06f;
            if (zeroThrottle) riskPremium += 0.10f;
            if (path == MsrHostingPathKind.FinancialTrading) riskPremium += 0.04f;

            // Volume / scale-commitment margin ("going big is rewarded" without exploding small hardware)
            float scaleMargin;
            switch (size)
            {
                case MsrContractSize.Medium:         scaleMargin = 1.06f; break;
                case MsrContractSize.High:           scaleMargin = 1.14f; break;
                case MsrContractSize.DedicatedGroup: scaleMargin = 1.22f; break;
                default:                             scaleMargin = 1.00f; break;
            }

            // Compress XML PayoutMul into gentle prestige variance (+/-10-12%) so <Shape> isn't double-counted
            float flavorMul = Mathf.Clamp(1.0f + (blueprintPayoutMul - 1.0f) * 0.25f, 0.90f, 1.12f);

            return (rawHardware * tierMul + opsStipend + wanTierStipend) * riskPremium * scaleMargin * flavorMul;
        }

        // =====================================================================
        // MULTI-ROLE MICROSERVICE VM NAMING ({client}-{hash3}-{role}-{seq:00})
        // =====================================================================
        private static readonly HashSet<string> LegacyGenericPrefixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "cloud-vm", "sim-node", "vault-idx", "ai-train", "ai-infer",
            "fin-core", "cdn-edge", "render-vm", "enclave-vm"
        };

        public static bool IsLegacyGenericPrefix(string prefix)
        {
            return string.IsNullOrWhiteSpace(prefix) || LegacyGenericPrefixes.Contains(prefix.Trim());
        }

        public static string GetClientSlug(string clientName)
        {
            if (MsrContractCatalog.TryGetClientSlug(clientName, out string slug))
                return slug;

            if (!string.IsNullOrWhiteSpace(clientName))
            {
                var chars = new char[4];
                int n = 0;
                for (int i = 0; i < clientName.Length && n < 4; i++)
                {
                    char ch = char.ToLowerInvariant(clientName[i]);
                    if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
                        chars[n++] = ch;
                }
                if (n >= 2) return new string(chars, 0, n);
            }
            return "cust";
        }

        /// <summary>
        /// Builds a unique, compact deployment prefix "{client}-{hash3}" (e.g. "valk-c4a")
        /// so even accepting the exact same contract twice from the same client produces zero collisions.
        /// </summary>
        public static string BuildDeploymentPrefix(
            string clientName, string title, int contractId, HashSet<string> usedPrefixes = null)
        {
            string client = GetClientSlug(clientName);
            for (int salt = 0; salt < 256; salt++)
            {
                uint h = ComputeFnv1a32($"{contractId}|{clientName}|{title}|{salt}");
                string tag = (h & 0xFFFu).ToString("x3");
                string candidate = $"{client}-{tag}";
                if (usedPrefixes == null || !usedPrefixes.Contains(candidate))
                    return candidate;
            }
            return $"{client}-{contractId:x3}";
        }

        private static uint ComputeFnv1a32(string text)
        {
            uint hash = 2166136261u;
            if (text != null)
            {
                for (int i = 0; i < text.Length; i++)
                {
                    hash ^= text[i];
                    hash *= 16777619u;
                }
            }
            return hash;
        }

        private static readonly string[] FallbackCloudCore = { "lb", "app", "db", "cache" };
        private static readonly string[] FallbackCloudScale = { "app" };
        private static readonly string[] FallbackSimCore = { "ctrl", "sim", "calc" };
        private static readonly string[] FallbackSimScale = { "sim" };
        private static readonly string[] FallbackColdCore = { "idx", "vault", "repl" };
        private static readonly string[] FallbackColdScale = { "vault" };
        private static readonly string[] FallbackAiCore = { "ps", "gpu", "eval" };
        private static readonly string[] FallbackAiScale = { "gpu" };
        private static readonly string[] FallbackFinCore = { "fix", "exec", "risk" };
        private static readonly string[] FallbackFinScale = { "exec" };
        private static readonly string[] FallbackMediaCore = { "ing", "edge", "cdn" };
        private static readonly string[] FallbackMediaScale = { "edge" };
        private static readonly string[] FallbackCadCore = { "disp", "rnd", "den" };
        private static readonly string[] FallbackCadScale = { "rnd" };
        private static readonly string[] FallbackBbCore = { "hsm", "enc", "c2" };
        private static readonly string[] FallbackBbScale = { "enc" };

        public static void GetTopologyRoles(
            MsrHostingPathKind path, string title, out string[] coreRoles, out string[] scaleRoles)
        {
            if (MsrContractCatalog.TryGetBlueprint(title, out MsrContractBlueprint bp) &&
                bp.CoreRoles != null && bp.CoreRoles.Length > 0)
            {
                coreRoles = bp.CoreRoles;
                scaleRoles = (bp.ScaleRoles != null && bp.ScaleRoles.Length > 0) ? bp.ScaleRoles : bp.CoreRoles;
                return;
            }

            // Clean per-path fallback for any custom/future titles (zero-allocation static arrays)
            switch (path)
            {
                case MsrHostingPathKind.CloudVms:
                    coreRoles = FallbackCloudCore; scaleRoles = FallbackCloudScale; return;
                case MsrHostingPathKind.ScientificSims:
                    coreRoles = FallbackSimCore; scaleRoles = FallbackSimScale; return;
                case MsrHostingPathKind.ColdStorage:
                    coreRoles = FallbackColdCore; scaleRoles = FallbackColdScale; return;
                case MsrHostingPathKind.AiTrainingHosting:
                    coreRoles = FallbackAiCore; scaleRoles = FallbackAiScale; return;
                case MsrHostingPathKind.FinancialTrading:
                    coreRoles = FallbackFinCore; scaleRoles = FallbackFinScale; return;
                case MsrHostingPathKind.MediaEntertainment:
                    coreRoles = FallbackMediaCore; scaleRoles = FallbackMediaScale; return;
                case MsrHostingPathKind.CadRendering:
                    coreRoles = FallbackCadCore; scaleRoles = FallbackCadScale; return;
                default:
                    coreRoles = FallbackBbCore; scaleRoles = FallbackBbScale; return;
            }
        }

        /// <summary>
        /// Generates the next multi-role microservice VM name for a Contract:
        /// "{client}-{hash3}-{role}-{roleSeq:00}" (e.g. "valk-c4a-lb-01", "valk-c4a-web-01", "valk-c4a-web-02").
        /// </summary>
        public static string NextTopologyVmName(MsrActiveContract c, int forcedSlotIndex = -1)
        {
            if (c == null) return "vm-01";
            string deployPrefix = string.IsNullOrWhiteSpace(c.VmPrefix)
                ? BuildDeploymentPrefix(c.ClientName, c.Title, c.ContractId)
                : c.VmPrefix;

            GetTopologyRoles(c.Path, c.Title, out string[] coreRoles, out string[] scaleRoles);

            int slotIdx = forcedSlotIndex >= 0 ? forcedSlotIndex : Math.Max(0, c.NextVmSequence - 1);
            if (forcedSlotIndex < 0) c.NextVmSequence++;

            string role = ResolveTopologyRoleForSlot(coreRoles, scaleRoles, slotIdx);

            // Pick lowest unused per-role instance number (01, 02, 03...) across this Contract's VMs
            string rolePrefix = $"{deployPrefix}-{role}-";
            int roleNum = 1;
            while (true)
            {
                string candidate = $"{rolePrefix}{roleNum:00}";
                bool exists = false;
                for (int i = 0; i < c.Vms.Count; i++)
                {
                    if (string.Equals(c.Vms[i].Name, candidate, StringComparison.OrdinalIgnoreCase))
                    {
                        exists = true;
                        break;
                    }
                }
                if (!exists) return candidate;
                roleNum++;
            }
        }

        // =====================================================================
        // ENTERPRISE VM CLASSES & ROLE-BASED HARDWARE SIZING
        // =====================================================================
        public static string GetVmClassTag(MsrVmClass vmClass)
        {
            switch (vmClass)
            {
                case MsrVmClass.Control:     return "CTL";
                case MsrVmClass.App:         return "APP";
                case MsrVmClass.Memory:      return "MEM";
                case MsrVmClass.Storage:     return "STO";
                case MsrVmClass.EdgeNet:     return "NET";
                case MsrVmClass.Compute:     return "HPC";
                case MsrVmClass.Accelerator: return "GPU";
                default:                     return "APP";
            }
        }

        public static string GetVmClassFullName(MsrVmClass vmClass)
        {
            switch (vmClass)
            {
                case MsrVmClass.Control:     return "Control / Identity";
                case MsrVmClass.App:         return "App / Service";
                case MsrVmClass.Memory:      return "Memory / Database";
                case MsrVmClass.Storage:     return "Storage / Archive";
                case MsrVmClass.EdgeNet:     return "Edge / Network";
                case MsrVmClass.Compute:     return "Compute / Solver";
                case MsrVmClass.Accelerator: return "Accelerator / GPU";
                default:                     return "App / Service";
            }
        }

        /// <summary>
        /// Maps a microservice role token (e.g. "auth", "db", "llm", "cfd") to its base Enterprise VM Class.
        /// </summary>
        public static MsrVmClass GetBaseVmClassForRole(string role)
        {
            switch ((role ?? string.Empty).Trim().ToLowerInvariant())
            {
                // Control / Identity / Load Balancers / Orchestrators / HSM (tiny, 0 GPU)
                case "lb":
                case "gw":
                case "auth":
                case "dir":
                case "ctrl":
                case "sched":
                case "disp":
                case "ps":
                case "fix":
                case "kms":
                case "hsm":
                case "aud":
                case "mon":
                case "alrt":
                case "pub":
                case "norm":
                case "rep":
                    return MsrVmClass.Control;

                // Memory / Database / Ledgers / In-Memory Caches (RAM + I/O heavy, 0 GPU)
                case "db":
                case "tsdb":
                case "cache":
                case "ledg":
                case "book":
                case "setl":
                case "clr":
                case "bio":
                case "shrd":
                case "spec":
                case "ephem":
                case "lake":
                case "rag":
                    return MsrVmClass.Memory;

                // Storage / Archive / Cold Vaults / Texture Repositories (SAN heavy, light CPU, 0 GPU)
                case "idx":
                case "cat":
                case "meta":
                case "vault":
                case "arch":
                case "mirr":
                case "repl":
                case "scrub":
                case "seq":
                case "comp":
                case "org":
                case "drm":
                case "vlt":
                case "tex":
                    return MsrVmClass.Storage;

                // Edge / Network / Broadcast / Telemetry Ingest / Radar (high WAN, 0 GPU)
                case "ing":
                case "cdn":
                case "edge":
                case "mux":
                case "feed":
                case "sig":
                case "rdr":
                    return MsrVmClass.EdgeNet;

                // Heavy Compute / Solvers / HFT Execution / Decryption (high CPU; uses GPU on GPU contracts)
                case "cfd":
                case "nbody":
                case "assay":
                case "therm":
                case "mesh":
                case "fem":
                case "rad":
                case "calc":
                case "seis":
                case "grid":
                case "clim":
                case "hydro":
                case "arb":
                case "mtch":
                case "exec":
                case "risk":
                case "dec":
                case "tac":
                    return MsrVmClass.Compute;

                // Accelerator / GPU Workers (AI Training, Inference, Raytracing, Physics, Quant, Transcode)
                case "vis":
                case "hvac":
                case "trn":
                case "rl":
                case "diff":
                case "llm":
                case "inf":
                case "rsn":
                case "vlm":
                case "tts":
                case "rnd":
                case "rt":
                case "bake":
                case "fea":
                case "cad":
                case "sim":
                case "den":
                case "xcod":
                case "fold":
                case "mhd":
                case "plasma":
                case "mag":
                case "qnt":
                case "gpu":
                    return MsrVmClass.Accelerator;

                // App / Web / API / ERP / Enclaves / General Microservices
                default:
                    return MsrVmClass.App;
            }
        }

        /// <summary>
        /// Effective display VM Class for any live VM (derived cleanly from VM name + live GPU demand,
        /// so zero new save fields are required and GPU badges only show when GPU is actually used).
        /// </summary>
        public static MsrVmClass GetEffectiveVmClass(string vmName, int vmGpuCores)
        {
            if (vmGpuCores > 0)
                return MsrVmClass.Accelerator;
            MsrVmClass baseCls = GetBaseVmClassForRole(ExtractRoleFromVmName(vmName));
            return baseCls == MsrVmClass.Accelerator ? MsrVmClass.Compute : baseCls;
        }

        /// <summary>
        /// Zero-lock, zero-switch fast path using a transient cache stored directly on <see cref="MsrVmInstance"/>.
        /// </summary>
        public static MsrVmClass GetEffectiveVmClass(MsrVmInstance vm)
        {
            if (vm == null) return MsrVmClass.App;
            if (vm.GpuCores > 0) return MsrVmClass.Accelerator;
            if (!ReferenceEquals(vm._cachedRoleForName, vm.Name))
            {
                MsrVmClass baseCls = GetBaseVmClassForRole(ExtractRoleFromVmName(vm.Name));
                vm._cachedBaseClass = baseCls == MsrVmClass.Accelerator ? MsrVmClass.Compute : baseCls;
                vm._cachedRoleForName = vm.Name;
                vm._hasCachedProfile = false;
            }
            return vm._cachedBaseClass;
        }

        public static string GetRoleForSlot(MsrHostingPathKind path, string title, int slotIndex)
        {
            GetTopologyRoles(path, title, out string[] coreRoles, out string[] scaleRoles);
            return ResolveTopologyRoleForSlot(coreRoles, scaleRoles, Math.Max(0, slotIndex));
        }

        private static string ResolveTopologyRoleForSlot(string[] coreRoles, string[] scaleRoles, int slotIndex)
        {
            if (slotIndex < coreRoles.Length)
                return coreRoles[slotIndex];

            int extraIdx = slotIndex - coreRoles.Length;
            if (extraIdx > 0 && extraIdx % 8 == 0)
            {
                string dataRole = FindCoreRoleForClasses(coreRoles, scaleRoles, MsrVmClass.Memory, MsrVmClass.Storage);
                if (!string.IsNullOrEmpty(dataRole)) return dataRole;
            }
            if (extraIdx > 0 && extraIdx % 6 == 0)
            {
                string ctrlRole = FindCoreRoleForClasses(coreRoles, scaleRoles, MsrVmClass.Control, MsrVmClass.EdgeNet);
                if (!string.IsNullOrEmpty(ctrlRole)) return ctrlRole;
            }

            return scaleRoles[extraIdx % scaleRoles.Length];
        }

        private static string FindCoreRoleForClasses(string[] coreRoles, string[] scaleRoles, MsrVmClass c1, MsrVmClass c2)
        {
            for (int i = 0; i < coreRoles.Length; i++)
            {
                string cand = coreRoles[i];
                MsrVmClass cls = GetBaseVmClassForRole(cand);
                if (cls != c1 && cls != c2) continue;
                bool inScale = false;
                for (int s = 0; s < scaleRoles.Length; s++)
                {
                    if (string.Equals(scaleRoles[s], cand, StringComparison.OrdinalIgnoreCase))
                    {
                        inScale = true;
                        break;
                    }
                }
                if (!inScale) return cand;
            }
            return null;
        }

        /// <summary>
        /// Computes a realistic per-role VM hardware footprint from the contract's worker-level baseline template.
        /// Control/Identity nodes stay compact (2-8 vCPU, 0 GPU), Memory nodes pull extra RAM &amp; I/O,
        /// Storage nodes pull heavy SAN, Edge nodes pull high WAN, and GPU acceleration concentrates on workers.
        /// </summary>
        public static MsrVmSpec ComputeVmSpecForRole(
            string role,
            int baseCpu,
            int baseRam,
            int baseGpuCores,
            int baseGpuVram,
            float baseStorTb,
            float baseIoGbps,
            float baseWanGbps,
            bool forceGpuWorker = false)
        {
            MsrVmClass rawCls = GetBaseVmClassForRole(role);
            bool contractHasGpu = baseGpuCores > 0;
            bool getsGpu = contractHasGpu &&
                           (forceGpuWorker || rawCls == MsrVmClass.Accelerator || rawCls == MsrVmClass.Compute);

            MsrVmClass effectiveCls = getsGpu
                ? MsrVmClass.Accelerator
                : (rawCls == MsrVmClass.Accelerator ? MsrVmClass.Compute : rawCls);

            int cpu;
            int ram;
            int gpuCores = 0;
            int gpuVram = 0;
            float stor;
            float io;
            float wan;

            switch (effectiveCls)
            {
                case MsrVmClass.Control:
                    cpu = Math.Min(8, RoundEven(baseCpu * 0.25f, minVal: 2));
                    ram = Math.Min(32, RoundMultiple(baseRam * 0.25f, step: 4, minVal: 4));
                    stor = Math.Min(8f, RoundStorage(baseStorTb * 0.20f, minVal: 0.5f));
                    io = Math.Max(0.2f, Mathf.Round(baseIoGbps * 0.25f * 10f) * 0.1f);
                    wan = Math.Max(0.15f, Mathf.Round(baseWanGbps * 0.40f * 20f) * 0.05f);
                    break;

                case MsrVmClass.Memory:
                    cpu = RoundEven(baseCpu * 0.85f, minVal: 4);
                    ram = RoundMultiple(baseRam * 1.55f, step: 4, minVal: 8);
                    stor = RoundStorage(baseStorTb * 1.65f, minVal: 1.0f);
                    io = Math.Max(0.4f, Mathf.Round(baseIoGbps * 1.55f * 10f) * 0.1f);
                    wan = Math.Max(0.15f, Mathf.Round(baseWanGbps * 0.45f * 20f) * 0.05f);
                    break;

                case MsrVmClass.Storage:
                    cpu = Math.Min(12, RoundEven(baseCpu * 0.45f, minVal: 2));
                    ram = RoundMultiple(baseRam * 0.65f, step: 4, minVal: 8);
                    stor = RoundStorage(baseStorTb * 1.50f, minVal: 1.0f);
                    io = Math.Max(0.4f, Mathf.Round(baseIoGbps * 1.40f * 10f) * 0.1f);
                    wan = Math.Max(0.20f, Mathf.Round(baseWanGbps * 0.75f * 20f) * 0.05f);
                    break;

                case MsrVmClass.EdgeNet:
                    cpu = RoundEven(baseCpu * 0.75f, minVal: 2);
                    ram = RoundMultiple(baseRam * 0.75f, step: 4, minVal: 8);
                    stor = RoundStorage(baseStorTb * 0.85f, minVal: 0.5f);
                    io = Math.Max(0.3f, Mathf.Round(baseIoGbps * 1.10f * 10f) * 0.1f);
                    wan = Math.Max(0.30f, Mathf.Round(baseWanGbps * 1.70f * 20f) * 0.05f);
                    break;

                case MsrVmClass.Compute:
                    cpu = RoundEven(baseCpu * 1.15f, minVal: 4);
                    ram = RoundMultiple(baseRam * 1.05f, step: 4, minVal: 8);
                    stor = RoundStorage(baseStorTb * 1.05f, minVal: 1.0f);
                    io = Math.Max(0.4f, Mathf.Round(baseIoGbps * 1.05f * 10f) * 0.1f);
                    wan = Math.Max(0.20f, Mathf.Round(baseWanGbps * 0.85f * 20f) * 0.05f);
                    break;

                case MsrVmClass.Accelerator:
                    cpu = RoundEven(baseCpu * 1.05f, minVal: 4);
                    ram = RoundMultiple(baseRam * 1.05f, step: 4, minVal: 8);
                    gpuCores = baseGpuCores;
                    gpuVram = baseGpuVram;
                    stor = RoundStorage(baseStorTb * 1.10f, minVal: 1.0f);
                    io = Math.Max(0.5f, Mathf.Round(baseIoGbps * 1.15f * 10f) * 0.1f);
                    wan = Math.Max(0.20f, Mathf.Round(baseWanGbps * 0.90f * 20f) * 0.05f);
                    break;

                case MsrVmClass.App:
                default:
                    cpu = RoundEven(baseCpu * 0.80f, minVal: 2);
                    ram = RoundMultiple(baseRam * 0.85f, step: 4, minVal: 4);
                    stor = RoundStorage(baseStorTb * 0.75f, minVal: 0.5f);
                    io = Math.Max(0.3f, Mathf.Round(baseIoGbps * 0.80f * 10f) * 0.1f);
                    wan = Math.Max(0.20f, Mathf.Round(baseWanGbps * 1.00f * 20f) * 0.05f);
                    break;
            }

            return new MsrVmSpec(role, effectiveCls, cpu, ram, gpuCores, gpuVram, stor, io, wan);
        }

        /// <summary>
        /// Determines whether a slot index should be forced as a GPU worker (only when a GPU-enabled contract's
        /// first <paramref name="vmCount"/> roles would otherwise contain zero GPU/Compute roles).
        /// </summary>
        private static int FindFallbackGpuSlot(
            MsrHostingPathKind path, string title, int vmCount, int baseGpuCores)
        {
            if (baseGpuCores <= 0 || vmCount <= 0) return -1;
            int fallbackSlot = -1;
            for (int i = 0; i < vmCount; i++)
            {
                MsrVmClass c = GetBaseVmClassForRole(GetRoleForSlot(path, title, i));
                if (c == MsrVmClass.Accelerator || c == MsrVmClass.Compute)
                    return -1; // Already has a natural GPU/Compute worker!
                if (c != MsrVmClass.Control)
                    fallbackSlot = i;
            }
            return fallbackSlot >= 0 ? fallbackSlot : (vmCount - 1);
        }

        public static MsrVmSpec ComputeVmSpecForSlot(
            MsrHostingPathKind path,
            string title,
            int slotIndex,
            int referenceCount,
            int baseCpu,
            int baseRam,
            int baseGpuCores,
            int baseGpuVram,
            float baseStorTb,
            float baseIoGbps,
            float baseWanGbps)
        {
            string role = GetRoleForSlot(path, title, slotIndex);
            int fallbackGpuSlot = FindFallbackGpuSlot(path, title, Math.Max(1, referenceCount), baseGpuCores);
            return ComputeVmSpecForRole(
                role, baseCpu, baseRam, baseGpuCores, baseGpuVram, baseStorTb, baseIoGbps, baseWanGbps,
                forceGpuWorker: slotIndex == fallbackGpuSlot);
        }

        public static MsrVmSpec ComputeVmSpecForActiveSlot(MsrActiveContract c, int slotIndex, string roleOverride = null)
        {
            if (c == null) return default;
            string role = string.IsNullOrEmpty(roleOverride)
                ? GetRoleForSlot(c.Path, c.Title, slotIndex)
                : roleOverride;
            int refCount = Math.Max(c.MinVms, Math.Max(1, slotIndex + 1));
            int fallbackGpuSlot = FindFallbackGpuSlot(c.Path, c.Title, refCount, c.VmGpuCores);
            return ComputeVmSpecForRole(
                role, c.VmCpuCores, c.VmRamGb, c.VmGpuCores, c.VmGpuVramGb,
                c.VmStorageTb, c.VmStorageIoGbps, c.VmWanGbps,
                forceGpuWorker: slotIndex == fallbackGpuSlot);
        }

        public static MsrVmAggregateSpec ComputeOfferAggregate(MsrContractOffer o, int vmCount)
        {
            if (o == null || vmCount <= 0) return default;
            int cpu = 0, ram = 0, gpu = 0, vram = 0;
            float stor = 0f, io = 0f, wan = 0f;
            for (int i = 0; i < vmCount; i++)
            {
                MsrVmSpec s = ComputeVmSpecForSlot(
                    o.Path, o.Title, i, vmCount,
                    o.VmCpuCores, o.VmRamGb, o.VmGpuCores, o.VmGpuVramGb,
                    o.VmStorageTb, o.VmStorageIoGbps, o.VmWanGbps);
                cpu += s.CpuCores;
                ram += s.RamGb;
                gpu += s.GpuCores;
                vram += s.GpuVramGb;
                stor += s.StorageTb;
                io += s.StorageIoGbps;
                wan += s.WanGbps;
            }
            return new MsrVmAggregateSpec(cpu, ram, gpu, vram, stor, io, wan);
        }

        /// <summary>
        /// Computes the exact aggregate resource delta for adding <paramref name="addVms"/> scale-up VMs
        /// starting at <paramref name="c"/>'s next topology slot.
        /// </summary>
        public static MsrVmAggregateSpec ComputeScaleUpAggregate(MsrActiveContract c, int addVms)
        {
            if (c == null || addVms <= 0) return default;
            int cpu = 0, ram = 0, gpu = 0, vram = 0;
            float stor = 0f, io = 0f, wan = 0f;
            int baseSlot = Math.Max(0, c.NextVmSequence - 1);
            for (int i = 0; i < addVms; i++)
            {
                MsrVmSpec s = ComputeVmSpecForActiveSlot(c, baseSlot + i);
                cpu += s.CpuCores;
                ram += s.RamGb;
                gpu += s.GpuCores;
                vram += s.GpuVramGb;
                stor += s.StorageTb;
                io += s.StorageIoGbps;
                wan += s.WanGbps;
            }
            return new MsrVmAggregateSpec(cpu, ram, gpu, vram, stor, io, wan);
        }

        /// <summary>
        /// Formats a compact, readable VM class composition string for an Offer Card
        /// (e.g. "1 CTL · 1 APP · 2 GPU" or "1 CTL · 2 APP · 1 MEM").
        /// </summary>
        public static string FormatOfferVmClassMix(MsrContractOffer o)
        {
            if (o == null || o.StartVms <= 0) return string.Empty;
            int[] counts = new int[7];
            for (int i = 0; i < o.StartVms; i++)
            {
                MsrVmSpec s = ComputeVmSpecForSlot(
                    o.Path, o.Title, i, o.StartVms,
                    o.VmCpuCores, o.VmRamGb, o.VmGpuCores, o.VmGpuVramGb,
                    o.VmStorageTb, o.VmStorageIoGbps, o.VmWanGbps);
                counts[(int)s.Class]++;
            }

            var parts = new List<string>(4);
            for (int c = 0; c < counts.Length; c++)
            {
                if (counts[c] > 0)
                    parts.Add($"{counts[c]} {GetVmClassTag((MsrVmClass)c)}");
            }
            return string.Join(" · ", parts);
        }

        /// <summary>
        /// Returns the representative Scale-Up VM spec (the first scaleRole worker) for displaying on Offer Cards.
        /// </summary>
        public static MsrVmSpec GetPrimaryScaleWorkerSpec(MsrContractOffer o)
        {
            if (o == null) return default;
            GetTopologyRoles(o.Path, o.Title, out string[] coreRoles, out string[] scaleRoles);
            string role = (scaleRoles != null && scaleRoles.Length > 0) ? scaleRoles[0] : GetRoleForSlot(o.Path, o.Title, o.StartVms);
            return ComputeVmSpecForRole(
                role, o.VmCpuCores, o.VmRamGb, o.VmGpuCores, o.VmGpuVramGb,
                o.VmStorageTb, o.VmStorageIoGbps, o.VmWanGbps);
        }

        // =====================================================================
        // ROLE-DRIVEN LIVE CPU MHz WORKLOAD PROFILES (ORGANIC BUSYNESS!)
        // =====================================================================
        public readonly struct MsrVmRoleProfile
        {
            public readonly float BaseDuty;       // Average busyness fraction (0..1)
            public readonly float WaveAmp;        // Organic traffic cycle amplitude
            public readonly float BurstAmp;       // Periodic spike amplitude (cron/queries/bursts)
            public readonly float WavePeriodSec;  // Slow traffic wave period (seconds)
            public readonly float BurstPeriodSec; // Burst cycle period (seconds)

            public MsrVmRoleProfile(float baseDuty, float waveAmp, float burstAmp, float wavePeriodSec, float burstPeriodSec)
            {
                BaseDuty = baseDuty;
                WaveAmp = waveAmp;
                BurstAmp = burstAmp;
                WavePeriodSec = wavePeriodSec;
                BurstPeriodSec = burstPeriodSec;
            }
        }

        private static readonly object RoleCacheLock = new object();
        private static readonly Dictionary<string, string> RoleNameCache = new Dictionary<string, string>(256, StringComparer.Ordinal);

        /// <summary>
        /// Extracts the microservice role token from a VM name (e.g. "valk-c4a-web-01" -&gt; "web").
        /// Cached in a bounded dictionary so 0.5 s hypervisor ticks perform zero string allocations per VM.
        /// </summary>
        public static string ExtractRoleFromVmName(string vmName)
        {
            if (string.IsNullOrWhiteSpace(vmName)) return string.Empty;

            lock (RoleCacheLock)
            {
                if (RoleNameCache.TryGetValue(vmName, out string cached))
                    return cached;
            }

            string resolved;
            int lastDash = vmName.LastIndexOf('-');
            if (lastDash <= 0)
            {
                resolved = vmName.ToLowerInvariant();
            }
            else
            {
                int prevDash = vmName.LastIndexOf('-', lastDash - 1);
                int firstDash = vmName.IndexOf('-');
                // Standard format: {client}-{hash3}-{role}-{seq} (3+ dashes -> token before last dash)
                if (prevDash > firstDash && firstDash >= 0)
                    resolved = vmName.Substring(prevDash + 1, lastDash - prevDash - 1).ToLowerInvariant();
                else
                    resolved = vmName.Substring(0, firstDash).ToLowerInvariant();
            }

            lock (RoleCacheLock)
            {
                if (RoleNameCache.Count >= 4096)
                    RoleNameCache.Clear();
                RoleNameCache[vmName] = resolved;
            }
            return resolved;
        }

        /// <summary>
        /// Maps every microservice role from our contract topologies to an authentic enterprise CPU duty profile:
        ///   - Control / Auth / LB / Storage / Cache (6-14% avg): thrives at 4:1-6:1 overcommit!
        ///   - Web / API / App / CDN (15-24% avg): classic 4:1 Enterprise sweet spot (6:1 bursts!).
        ///   - Databases / Enclaves / GPU Inference (22-30% avg): 2:1-4:1 (GPUs carry inference compute!).
        ///   - Real-Time HFT / Transcode / GPU Train &amp; Render (36-46% avg): 2:1 (1:1 for zero-throttle HFT).
        ///   - Pure CPU HPC / Physics Solvers (62-78% avg): genuinely wants 1:1 Dedicated cores!
        /// </summary>
        public static MsrVmRoleProfile GetRoleWorkloadProfile(MsrVmInstance vm, MsrHostingPathKind fallbackPath)
        {
            if (vm == null) return GetRoleWorkloadProfile((string)null, fallbackPath);
            if (vm._hasCachedProfile && ReferenceEquals(vm._cachedRoleForName, vm.Name) && vm._cachedProfilePath == fallbackPath)
                return vm._cachedRoleProfile;

            if (!ReferenceEquals(vm._cachedRoleForName, vm.Name))
            {
                MsrVmClass baseCls = GetBaseVmClassForRole(ExtractRoleFromVmName(vm.Name));
                vm._cachedBaseClass = baseCls == MsrVmClass.Accelerator ? MsrVmClass.Compute : baseCls;
                vm._cachedRoleForName = vm.Name;
            }
            vm._cachedRoleProfile = GetRoleWorkloadProfile(vm.Name, fallbackPath);
            vm._cachedProfilePath = fallbackPath;
            vm._hasCachedProfile = true;
            return vm._cachedRoleProfile;
        }

        public static MsrVmRoleProfile GetRoleWorkloadProfile(string vmName, MsrHostingPathKind fallbackPath)
        {
            string role = ExtractRoleFromVmName(vmName);
            switch (role)
            {
                // 1. Light Control Plane / Load Balancers / Gateways / Auth / Directory (4-17%, ideal for 6:1)
                case "lb":
                case "gw":
                case "auth":
                case "dir":
                case "pub":
                case "norm":
                case "alrt":
                case "fix":
                case "sched":
                case "ctrl":
                case "disp":
                case "ps":
                    return new MsrVmRoleProfile(0.07f, 0.03f, 0.07f, 85f, 150f);

                // 2. Caches / Indexing / Cold Vaults / Audit / Metadata / HSM (6-24%, ideal for 6:1)
                case "cache":
                case "idx":
                case "cat":
                case "meta":
                case "vault":
                case "arch":
                case "mirr":
                case "repl":
                case "scrub":
                case "kms":
                case "hsm":
                case "aud":
                case "rep":
                case "seq":
                case "comp":
                case "org":
                case "drm":
                case "mon":
                case "tex":
                    return new MsrVmRoleProfile(0.10f, 0.04f, 0.10f, 110f, 195f);

                // 3. Web / Portals / APIs / ERP / CDN Edge / Ingest / SCADA (11-39%, classic 4:1 Cloud)
                case "web":
                case "portal":
                case "api":
                case "erp":
                case "app":
                case "wrk":
                case "nav":
                case "sync":
                case "ing":
                case "cdn":
                case "edge":
                case "rel":
                case "vr":
                case "tok":
                case "scada":
                case "asr":
                case "meteo":
                    return new MsrVmRoleProfile(0.18f, 0.07f, 0.14f, 95f, 165f);

                // 4. Databases / Ledgers / Enclaves / RAG / GPU AI Inference (17-47%, 2:1-4:1; GPUs carry AI math!)
                case "db":
                case "tsdb":
                case "ledg":
                case "book":
                case "setl":
                case "clr":
                case "vlt":
                case "c2":
                case "enc":
                case "airg":
                case "cryp":
                case "val":
                case "eval":
                case "emb":
                case "spec":
                case "ephem":
                case "lake":
                case "bio":
                case "shrd":
                case "rag":
                case "llm":
                case "inf":
                case "rsn":
                case "vlm":
                case "tts":
                case "gpu":
                    return new MsrVmRoleProfile(0.24f, 0.07f, 0.16f, 100f, 145f);

                // 5. Real-Time HFT Matching / Transcode / Radar / Signal Decryption (28-60%, 2:1 or 1:1 HFT)
                case "xcod":
                case "mux":
                case "arb":
                case "mtch":
                case "exec":
                case "risk":
                case "feed":
                case "qnt":
                case "dec":
                case "sig":
                case "tac":
                case "rdr":
                    return new MsrVmRoleProfile(0.36f, 0.08f, 0.16f, 75f, 120f);

                // 6. GPU-Offloaded Training & CAD Rendering (36-60% CPU data-loading/scene-prep while GPU runs hot!)
                case "trn":
                case "rl":
                case "diff":
                case "rnd":
                case "rt":
                case "bake":
                case "den":
                case "cad":
                    return new MsrVmRoleProfile(0.42f, 0.06f, 0.12f, 90f, 160f);

                // 7. Pure CPU-Bound HPC Batch Solvers / Physics / FEA / Climate (62-84% — genuinely needs 1:1!)
                case "cfd":
                case "nbody":
                case "assay":
                case "therm":
                case "mesh":
                case "fem":
                case "rad":
                case "calc":
                case "seis":
                case "grid":
                case "fold":
                case "mhd":
                case "plasma":
                case "clim":
                case "hydro":
                case "mag":
                case "vis":
                case "hvac":
                case "fea":
                case "sim":
                    return new MsrVmRoleProfile(0.68f, 0.06f, 0.10f, 90f, 180f);
            }

            // Fallback based on Hosting Path
            switch (fallbackPath)
            {
                case MsrHostingPathKind.ColdStorage:        return new MsrVmRoleProfile(0.10f, 0.04f, 0.10f, 110f, 190f);
                case MsrHostingPathKind.CloudVms:           return new MsrVmRoleProfile(0.18f, 0.07f, 0.14f, 95f, 165f);
                case MsrHostingPathKind.MediaEntertainment: return new MsrVmRoleProfile(0.24f, 0.07f, 0.14f, 85f, 150f);
                case MsrHostingPathKind.BlackBoxDefense:    return new MsrVmRoleProfile(0.26f, 0.07f, 0.15f, 90f, 145f);
                case MsrHostingPathKind.AiTrainingHosting:  return new MsrVmRoleProfile(0.28f, 0.07f, 0.14f, 95f, 150f);
                case MsrHostingPathKind.FinancialTrading:   return new MsrVmRoleProfile(0.36f, 0.08f, 0.16f, 75f, 120f);
                case MsrHostingPathKind.CadRendering:       return new MsrVmRoleProfile(0.42f, 0.06f, 0.12f, 90f, 160f);
                default:                                    return new MsrVmRoleProfile(0.64f, 0.06f, 0.10f, 90f, 170f);
            }
        }

        /// <summary>
        /// Estimates a VM's typical baseline CPU MHz consumption (used by Consolidated/Balanced DRS placement
        /// so Consolidated avoids packing a single server straight into CPU contention while idle servers sit open).
        /// Budgets for the contract's diurnal peak multiplier (1.15x for DayPeak/OffPeak, 1.00x for AlwaysOn).
        /// </summary>
        public static float EstimateVmBaselineMhz(
            int tier,
            MsrHostingPathKind path,
            string vmName,
            int cpuCores,
            MsrDiurnalProfile diurnalProfile = MsrDiurnalProfile.AlwaysOn)
        {
            if (cpuCores <= 0) return 0f;
            float tierClockMhz = MsrComputePhysics.GetRefCpuClockMhz(tier);
            MsrVmRoleProfile prof = GetRoleWorkloadProfile(vmName, path);
            float peakMult = MsrLivingVmSim.GetDiurnalPeakMultiplier(diurnalProfile);
            float estDuty = Mathf.Clamp(prof.BaseDuty * peakMult, 0.04f, 0.99f);
            return cpuCores * tierClockMhz * estDuty;
        }

        /// <summary>
        /// Evaluates a VM's smooth organic CPU MHz demand at the current simulation timestamp.
        /// VMs in the same Contract share correlated customer traffic cycles while keeping per-VM diversity.
        /// </summary>
        public static float EvaluateVmDemandMhz(
            MsrActiveContract c, MsrVmInstance vm, double simTimeSec, out float duty, float diurnalMult = 1.0f)
        {
            duty = 0f;
            if (c == null || vm == null || vm.CpuCores <= 0) return 0f;

            // Lifecycle-aware duty scaling for Cloning / Booting / Draining / Downloading VMs
            if (vm.Status == MsrVmStatus.Downloading || vm.Status == MsrVmStatus.Offline)
                return 0f;

            float tierClockMhz = MsrComputePhysics.GetRefCpuClockMhz(c.Tier);
            float maxVmMhz = vm.CpuCores * tierClockMhz;

            if (vm.Status == MsrVmStatus.Provisioning)
            {
                duty = vm.LifecycleProgress <= 0.001f ? 0f : (vm.LifecycleProgress < 0.75f ? 0.18f : 0.45f);
                return maxVmMhz * duty;
            }
            if (vm.Status == MsrVmStatus.ShuttingDown)
            {
                duty = Mathf.Lerp(0.28f, 0f, vm.LifecycleProgress);
                return maxVmMhz * duty;
            }

            if (c.Mode == MsrWorkloadMode.BatchJob)
            {
                MsrVmClass vmCls = GetEffectiveVmClass(vm);
                if (vmCls == MsrVmClass.Compute || vmCls == MsrVmClass.Accelerator)
                {
                    duty = Mathf.Clamp(0.965f + 0.020f * vm.VmComputeJitter, 0.95f, 0.99f);
                    return maxVmMhz * duty;
                }
                duty = Mathf.Clamp(0.16f * (1f + 0.08f * vm.VmComputeJitter), 0.08f, 0.28f);
                return maxVmMhz * duty;
            }

            MsrVmClass vmClass = GetEffectiveVmClass(vm);
            MsrVmRoleProfile prof = GetRoleWorkloadProfile(vm, c.Path);

            // Burst-inclusive baseline matches MsrMeteredBilling.AccumulateVmExpected so stationary UsageIndex stays revenue-neutral
            float baseMeanDuty = prof.BaseDuty + 0.1284f * prof.BurstAmp;
            float cpuMult = MsrWorkloadDirector.GetEffectiveCpuMult(c, vm, vmClass);
            duty = Mathf.Clamp(baseMeanDuty * cpuMult * diurnalMult, 0.04f, 0.99f);
            return maxVmMhz * duty;
        }
    }
}
