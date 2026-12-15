using System;
using System.Collections.Generic;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Contract billing, 60-second SLA cycle payouts, batch completion payouts,
    /// SLA breach fines, offboarding penalties, reputation XP, and completion history.
    /// </summary>
    internal static class MsrContractBillingService
    {
        public static void ProcessSlaCycleTick(
            MsrActiveContract c, float dt, float tickUsageIndex, bool slaPayoutOk, bool inNotice)
        {
            float clampedTickUsage = MsrMeteredBilling.ClampUsageIndex(tickUsageIndex);
            float minSlaFactor = MsrHypervisorEngine.SlaPayoutMinHealth / 100f;
            float tickSlaFactor = slaPayoutOk
                ? Mathf.Clamp(c.SlaHealth / 100f, minSlaFactor, 1.0f)
                : 0f;

            c.CycleTimerSeconds += dt;
            if (tickSlaFactor > 0f)
            {
                c.CyclePayableSeconds += dt * tickSlaFactor;
                c.CycleUsageIntegral += clampedTickUsage * dt * tickSlaFactor;
            }
            if (c.CycleTimerSeconds < MsrHypervisorEngine.SlaCycleSeconds)
                return;

            float elapsedWindow = Math.Max(MsrHypervisorEngine.SlaCycleSeconds, c.CycleTimerSeconds);
            float payableSec = Mathf.Clamp(c.CyclePayableSeconds, 0f, elapsedWindow);
            float avgSlaPayFactor = payableSec / elapsedWindow;
            float avgUsageIndex = payableSec > 0.0001f
                ? MsrMeteredBilling.ClampUsageIndex(c.CycleUsageIntegral / payableSec)
                : MsrMeteredBilling.MinUsageIndex;

            c.CycleTimerSeconds -= MsrHypervisorEngine.SlaCycleSeconds;
            if (c.CycleTimerSeconds > 0.001f && tickSlaFactor > 0f)
            {
                c.CyclePayableSeconds = c.CycleTimerSeconds * tickSlaFactor;
                c.CycleUsageIntegral = clampedTickUsage * c.CyclePayableSeconds;
            }
            else
            {
                c.CyclePayableSeconds = 0f;
                c.CycleUsageIntegral = 0f;
            }

            if (avgSlaPayFactor <= 0.0001f)
                return;

            // Live/Settled rate is Cr/hour; accrue smoothly every 60 s with fractional carry
            float settledRateCrHr = MsrMeteredBilling.EvaluateSettledRateCrHr(
                c, avgUsageIndex, MsrConfig.ContractPayoutMultiplier, MsrHypervisorContext.MarketRateMultiplier, avgSlaPayFactor);
            double exactTickCr = settledRateCrHr / 60.0;
            double totalWithCarry = exactTickCr + c.FractionalCreditRemainder;
            int payout = (int)Math.Floor(totalWithCarry);
            c.FractionalCreditRemainder = (float)(totalWithCarry - payout);
            if (payout > 0)
            {
                MsrHypervisorContext.AccountCredits += payout;
                c.TotalEarnedCredits += payout;
            }
            if (avgSlaPayFactor >= minSlaFactor * 0.80f)
            {
                c.CyclesPaid++;
                // Steady Reputation growth every 3 paid healthy cycles (paused once serving termination notice)
                if (!inNotice && c.SlaHealth >= 90f && (c.CyclesPaid % 3) == 0)
                    AwardReputation(c.Path, Math.Max(4, c.ReputationReward / 4), countCompletion: false);
            }
        }

        public static void CompleteBatchContract(MsrActiveContract c, List<MsrActiveContract> toRemove)
        {
            c.Phase = MsrContractPhase.Completed;
            int payout = Math.Max(1, Mathf.RoundToInt(c.CurrentPayoutPerCycle * MsrConfig.ContractPayoutMultiplier));
            MsrHypervisorContext.AccountCredits += payout;
            c.TotalEarnedCredits += payout;
            AwardReputation(c.Path, c.ReputationReward, countCompletion: true);
            RecordHistory(c, succeeded: true, repDelta: c.ReputationReward, $"Batch completed (+{payout:N0} Cr)");
            toRemove.Add(c);
        }

        public static void ComputeContractBreachPenalty(
            MsrWorkloadMode mode,
            int payoutPerCycle,
            int reputationReward,
            bool strictZeroThrottle,
            bool requiresBlackBoxL2,
            out int creditFine,
            out int repLoss)
        {
            bool highStakes = strictZeroThrottle || requiresBlackBoxL2;
            float mult = MsrConfig.ContractPayoutMultiplier;
            if (mode == MsrWorkloadMode.SlaContinuous)
            {
                // Moderate SLA fine: 2 hrs of hourly rate (3 hrs for Strict Zero-Throttle or Black-Box)
                float hours = highStakes ? 3.0f : 2.0f;
                creditFine = Math.Max(10, Mathf.RoundToInt(payoutPerCycle * hours * mult));
            }
            else
            {
                // Batch miss/abandonment fine: 50% of Batch reward (75% for Strict/Black-Box)
                float frac = highStakes ? 0.75f : 0.50f;
                creditFine = Math.Max(10, Mathf.RoundToInt(payoutPerCycle * frac * mult));
            }

            // Heavy Reputation penalty: 1.5x contract Rep (2.0x for Strict/Black-Box), min 25 XP
            float repMult = highStakes ? 2.0f : 1.5f;
            repLoss = Math.Max(25, Mathf.RoundToInt(reputationReward * repMult));
        }

        public static void ComputeOfferBreachPenalty(MsrContractOffer offer, out int creditFine, out int repLoss)
        {
            if (offer == null) { creditFine = 0; repLoss = 0; return; }
            ComputeContractBreachPenalty(
                offer.Mode, offer.PayoutPerCycle, offer.ReputationReward,
                offer.StrictZeroThrottle, offer.RequiresBlackBoxL2,
                out creditFine, out repLoss);
        }

        public static void ComputeActiveBreachPenalty(MsrActiveContract c, out int creditFine, out int repLoss)
        {
            if (c == null) { creditFine = 0; repLoss = 0; return; }
            ComputeContractBreachPenalty(
                c.Mode, c.CurrentPayoutPerCycle, c.ReputationReward,
                c.StrictZeroThrottle, c.RequiresBlackBoxL2,
                out creditFine, out repLoss);
        }

        public static float ComputeUnhealthyOffboardScale(float slaHealth)
        {
            if (slaHealth >= MsrHypervisorEngine.SlaPayoutMinHealth) return 0f;
            return Mathf.Clamp((MsrHypervisorEngine.SlaPayoutMinHealth - slaHealth) / MsrHypervisorEngine.SlaPayoutMinHealth, 0.15f, 0.90f);
        }

        public static void ComputeUnhealthyOffboardPenalty(MsrActiveContract c, out int creditFine, out int repLoss)
        {
            if (c == null || c.SlaHealth >= MsrHypervisorEngine.SlaPayoutMinHealth) { creditFine = 0; repLoss = 0; return; }
            float scale = ComputeUnhealthyOffboardScale(c.SlaHealth);
            ComputeActiveBreachPenalty(c, out int baseFine, out int baseRep);
            creditFine = Math.Max(5, Mathf.RoundToInt(baseFine * scale));
            repLoss = Math.Max(5, Mathf.RoundToInt(baseRep * scale));
        }

        public static void ApplyContractBreachPenalty(
            MsrActiveContract c,
            float scaleFactor,
            string reason,
            out int chargedFine,
            out int repLost,
            out int oldRank,
            out int newRank)
        {
            c.Phase = MsrContractPhase.Failed;
            ComputeActiveBreachPenalty(c, out int baseFine, out int baseRep);
            float sf = Mathf.Clamp(scaleFactor, 0.10f, 1.0f);
            chargedFine = Math.Max(5, Mathf.RoundToInt(baseFine * sf));
            repLost = Math.Max(5, Mathf.RoundToInt(baseRep * sf));

            // Deduct breach damages directly from AccountCredits (may go negative -> SLA Debt!)
            MsrHypervisorContext.AccountCredits -= chargedFine;
            c.TotalEarnedCredits -= chargedFine;

            oldRank = 1;
            newRank = 1;
            int idx = (int)c.Path;
            if (idx >= 0 && idx < MsrHypervisorContext.Reputations.Length)
            {
                oldRank = MsrHypervisorContext.Reputations[idx].Rank;
                MsrHypervisorContext.Reputations[idx].Xp = Math.Max(0, MsrHypervisorContext.Reputations[idx].Xp - repLost);
                newRank = MsrHypervisorContext.Reputations[idx].Rank;
                if (newRank < oldRank)
                    DemoteOverRankOffersForPath(c.Path, newRank);
            }

            string rankSuffix = newRank < oldRank ? $" · Rank {oldRank}->{newRank}!" : string.Empty;
            string detail = $"{reason} · Fine -{chargedFine:N0} Cr · -{repLost} Rep{rankSuffix}";
            RecordHistory(c, succeeded: false, repDelta: -repLost, detail);
        }

        private static void DemoteOverRankOffersForPath(MsrHostingPathKind path, int newRank)
        {
            HashSet<string> excluded = MsrHypervisorContext.BuildExcludedOfferTitles(includeAvailableOffers: true);
            for (int i = 0; i < MsrHypervisorContext.AvailableOffers.Count; i++)
            {
                MsrContractOffer o = MsrHypervisorContext.AvailableOffers[i];
                if (o.Path == path && o.Tier > newRank)
                {
                    int repTier = Math.Min(newRank, MsrContractGenerator.PickTierForRank(newRank, path, MsrHypervisorContext.Rng, preferEntry: true));
                    MsrContractSize repSize = o.IsDedicatedGroup
                        ? MsrContractSize.DedicatedGroup
                        : MsrContractGenerator.PickSharedSizeForRank(newRank, MsrHypervisorContext.Rng, preferCompact: true);
                    MsrContractOffer replacement = MsrContractGenerator.CreateOffer(
                        path, Math.Max(1, repTier), MsrHypervisorContext.NextOfferId++, MsrHypervisorContext.Rng, excluded, repSize);
                    MsrHypervisorContext.AvailableOffers[i] = replacement;
                    excluded.Add(replacement.Title);
                }
            }
        }

        public static void FailContract(MsrActiveContract c, string reason, List<MsrActiveContract> toRemove)
        {
            ApplyContractBreachPenalty(c, 1.0f, reason, out _, out _, out _, out _);
            toRemove.Add(c);
        }

        public static void AwardReputation(MsrHostingPathKind path, int xp, bool countCompletion)
        {
            int idx = (int)path;
            if (idx < 0 || idx >= MsrHypervisorContext.Reputations.Length) return;
            MsrHypervisorContext.Reputations[idx].Xp = Math.Min(MsrPathReputation.MaxXp, MsrHypervisorContext.Reputations[idx].Xp + Math.Max(0, xp));
            if (countCompletion) MsrHypervisorContext.Reputations[idx].CompletedContracts++;
        }

        public static void RecordHistory(MsrActiveContract c, bool succeeded, int repDelta, string note)
        {
            MsrHypervisorContext.RecentHistory.Insert(0, new MsrCompletedLogEntry
            {
                ContractId = c.ContractId,
                Title = c.Title,
                ClientName = c.ClientName,
                Path = c.Path,
                Succeeded = succeeded,
                TotalEarnedCredits = c.TotalEarnedCredits,
                RepDelta = repDelta,
                OutcomeNote = note
            });
            while (MsrHypervisorContext.RecentHistory.Count > MsrHypervisorContext.MaxHistoryEntries)
                MsrHypervisorContext.RecentHistory.RemoveAt(MsrHypervisorContext.RecentHistory.Count - 1);
        }
    }
}
