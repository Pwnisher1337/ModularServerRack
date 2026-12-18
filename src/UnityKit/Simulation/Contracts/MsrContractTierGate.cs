using System;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Strict Dual-Gate progression authority determining which Contract Hardware Tiers (T1–T4)
    /// can appear on the Rolling Tender Board and in Faction Story Arcs.
    ///
    /// Unlock rules (Creative mode automatically unlocks T1–T4):
    ///   - T1: Always unlocked (Day 1 starter tenders; Low/Medium only, no Dedicated leases).
    ///   - T2: >= 1 Tier-2 Hardware R&amp;D node unlocked  AND  (Path Rank >= 2  OR  >= 3 completed contracts &amp; >= 200 total XP).
    ///   - T3: >= 1 Tier-3 Hardware R&amp;D node unlocked  AND  (Path Rank >= 3  OR  >= 8 completed contracts &amp; >= 700 total XP).
    ///   - T4: >= 1 Tier-4 Hardware R&amp;D node unlocked  AND  (Path Rank >= 4  OR  >= 15 completed contracts &amp; >= 1,600 total XP).
    /// </summary>
    public static class MsrContractTierGate
    {
        public const int T2GlobalContractsReq = 3;
        public const int T2GlobalXpReq        = 200;
        public const int T3GlobalContractsReq = 8;
        public const int T3GlobalXpReq        = 700;
        public const int T4GlobalContractsReq = 15;
        public const int T4GlobalXpReq        = 1600;

        /// <summary>Highest hardware tier (1..4) unlocked via non-software R&amp;D nodes.</summary>
        public static int GetRdHardwareTier()
        {
            if (MsrDifficultyProfile.CurrentTier == MsrDifficultyTier.Creative)
                return 4;

            int tier = 1;
            MsrResearchNode[] nodes = MsrResearchEngine.Nodes;
            if (nodes != null)
            {
                for (int i = 0; i < nodes.Length; i++)
                {
                    MsrResearchNode n = nodes[i];
                    if (n != null && n.Unlocked && !n.IsSoftwareNode && n.TargetTier > tier)
                        tier = n.TargetTier;
                }
            }
            return Mathf.Clamp(tier, 1, 4);
        }

        public static void GetGlobalReputationTotals(out int totalXp, out int totalCompleted, out int maxPathRank)
        {
            totalXp = 0;
            totalCompleted = 0;
            maxPathRank = 1;
            MsrPathReputation[] reps = MsrHypervisorContext.Reputations;
            if (reps == null) return;
            for (int i = 0; i < reps.Length; i++)
            {
                if (reps[i] == null) continue;
                totalXp += reps[i].Xp;
                totalCompleted += reps[i].CompletedContracts;
                if (reps[i].Rank > maxPathRank) maxPathRank = reps[i].Rank;
            }
        }

        /// <summary>Highest tier (1..4) whose Reputation half of the Dual Gate is satisfied for a specific path.</summary>
        public static int GetReputationTierForPath(MsrHostingPathKind path)
        {
            if (MsrDifficultyProfile.CurrentTier == MsrDifficultyTier.Creative)
                return 4;

            int pathRank = MsrHypervisorContext.GetReputationRank(path);
            GetGlobalReputationTotals(out int totalXp, out int totalCompleted, out _);

            int globalTier = 1;
            if (totalCompleted >= T4GlobalContractsReq && totalXp >= T4GlobalXpReq) globalTier = 4;
            else if (totalCompleted >= T3GlobalContractsReq && totalXp >= T3GlobalXpReq) globalTier = 3;
            else if (totalCompleted >= T2GlobalContractsReq && totalXp >= T2GlobalXpReq) globalTier = 2;

            return Mathf.Clamp(Math.Max(pathRank, globalTier), 1, 4);
        }

        /// <summary>Strict Dual-Gate max unlocked contract tier (1..4) for a specific Hosting Path.</summary>
        public static int GetMaxUnlockedTierForPath(MsrHostingPathKind path)
        {
            if (MsrDifficultyProfile.CurrentTier == MsrDifficultyTier.Creative)
                return 4;

            int rdTier = GetRdHardwareTier();
            int repTier = GetReputationTierForPath(path);
            return Mathf.Clamp(Math.Min(rdTier, repTier), 1, 4);
        }

        /// <summary>Highest unlocked contract tier (1..4) across any Hosting Path.</summary>
        public static int GetGlobalMaxUnlockedTier()
        {
            if (MsrDifficultyProfile.CurrentTier == MsrDifficultyTier.Creative)
                return 4;

            int rdTier = GetRdHardwareTier();
            GetGlobalReputationTotals(out int totalXp, out int totalCompleted, out int maxPathRank);
            int globalRepTier = 1;
            if (totalCompleted >= T4GlobalContractsReq && totalXp >= T4GlobalXpReq) globalRepTier = 4;
            else if (totalCompleted >= T3GlobalContractsReq && totalXp >= T3GlobalXpReq) globalRepTier = 3;
            else if (totalCompleted >= T2GlobalContractsReq && totalXp >= T2GlobalXpReq) globalRepTier = 2;

            int bestRepTier = Math.Max(maxPathRank, globalRepTier);
            return Mathf.Clamp(Math.Min(rdTier, bestRepTier), 1, 4);
        }

        /// <summary>Dedicated Group cluster leases &amp; High (16–28 VM) contracts unlock at Tier 2+.</summary>
        public static bool CanSpawnDedicatedForPath(MsrHostingPathKind path) =>
            GetMaxUnlockedTierForPath(path) >= 2;

        /// <summary>Formats a crisp single-line hover summary explaining current Tier Access and exact next unlock criteria.</summary>
        public static string FormatTierAccessHint()
        {
            if (MsrDifficultyProfile.CurrentTier == MsrDifficultyTier.Creative)
                return "Tier Access: T1–T4 All Unlocked (Creative Sandbox Mode).";

            int globalUnlocked = GetGlobalMaxUnlockedTier();
            int rdTier = GetRdHardwareTier();
            GetGlobalReputationTotals(out int totalXp, out int totalCompleted, out int maxPathRank);

            if (globalUnlocked >= 4)
                return $"Tier Access: T1–T4 Unlocked (R&D T{rdTier} · {totalCompleted} completed contracts · {totalXp:N0} total Rep XP).";

            int nextTier = globalUnlocked + 1;
            int reqContracts = nextTier == 2 ? T2GlobalContractsReq : (nextTier == 3 ? T3GlobalContractsReq : T4GlobalContractsReq);
            int reqXp        = nextTier == 2 ? T2GlobalXpReq        : (nextTier == 3 ? T3GlobalXpReq        : T4GlobalXpReq);
            int pathRankXp   = nextTier == 2 ? 100                  : (nextTier == 3 ? 350                  : 800);

            bool rdOk = rdTier >= nextTier;
            bool repOk = maxPathRank >= nextTier || (totalCompleted >= reqContracts && totalXp >= reqXp);
            string rdTag  = rdOk  ? $"[OK] T{nextTier} Hardware R&D" : $"[ ] Unlock any T{nextTier} Hardware R&D node";
            string repTag = repOk ? $"[OK] Standing Qualified"
                                  : $"[ ] Path Rank {nextTier} ({pathRankXp} XP) OR {totalCompleted}/{reqContracts} contracts & {totalXp}/{reqXp} total XP";

            return $"Strict Tender Access: T1{(globalUnlocked > 1 ? $"–T{globalUnlocked}" : "")}. Next (T{nextTier}): {rdTag}  +  {repTag}.";
        }
    }
}
