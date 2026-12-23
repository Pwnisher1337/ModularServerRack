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
            if (c != null && c.IsClearanceTrial) return; // Clearance Trials award Trade Clearance on maturity, not Cr/hr

            float clampedTickUsage = MsrMeteredBilling.ClampUsageIndex(tickUsageIndex);
            float minSlaFactor = MsrHypervisorEngine.SlaPayoutMinHealth / 100f;
            float tickSlaFactor = slaPayoutOk
                ? Mathf.Clamp(c.SlaHealth / 100f, minSlaFactor, 1.0f)
                : 0f;

            c.CycleTimerSeconds += dt;
            if (!inNotice)
            {
                c.StatementElapsedSec += dt;
                if (slaPayoutOk && c.SlaHealth >= 95f)
                    c.StatementHealthySec += dt;
            }
            if (tickSlaFactor > 0f)
            {
                c.CyclePayableSeconds += dt * tickSlaFactor;
                c.CycleUsageIntegral += clampedTickUsage * dt * tickSlaFactor;
            }
            if (c.CycleTimerSeconds < MsrHypervisorEngine.SlaCycleSeconds)
            {
                if (!inNotice && c.ContractTermSeconds > 1f &&
                    c.StatementElapsedSec >= MsrCalendarAndMarketMath.GetCadenceDurationSeconds(c.BillingCadence) + 1f)
                {
                    SettleStatementPeriod(c, isProRataMaturity: false);
                }
                return;
            }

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

            if (avgSlaPayFactor > 0.0001f)
            {
                // Live/Settled rate is Cr/hour; accrue smoothly every 60 s with fractional carry
                float effMarket = MsrGlobalMarketEngine.GetContractEffectiveRateMultiplier(c);
                float settledRateCrHr = MsrMeteredBilling.EvaluateSettledRateCrHr(
                    c, avgUsageIndex, MsrDifficultyProfile.EffectivePayoutMult, effMarket, avgSlaPayFactor);
                double exactTickCr = settledRateCrHr / 60.0;
                double totalWithCarry = exactTickCr + c.FractionalCreditRemainder;
                int payout = (int)Math.Floor(totalWithCarry);
                c.FractionalCreditRemainder = (float)(totalWithCarry - payout);
                if (payout > 0)
                {
                    MsrHypervisorContext.AccountCredits += payout;
                    c.TotalEarnedCredits += payout;
                    if (!inNotice)
                        c.StatementAccruedCr += payout;
                }
                if (avgSlaPayFactor >= minSlaFactor * 0.80f)
                {
                    c.CyclesPaid++;
                    // Steady Reputation growth every 3 paid healthy cycles (paused once serving termination notice)
                    if (!inNotice && c.SlaHealth >= 90f && (c.CyclesPaid % 3) == 0)
                        AwardReputation(c.Path, Math.Max(4, c.ReputationReward / 4), countCompletion: false);
                }
            }

            if (!inNotice && c.ContractTermSeconds > 1f &&
                c.StatementElapsedSec >= MsrCalendarAndMarketMath.GetCadenceDurationSeconds(c.BillingCadence))
            {
                SettleStatementPeriod(c, isProRataMaturity: false);
            }
        }

        public static void SettleStatementPeriod(MsrActiveContract c, bool isProRataMaturity)
        {
            if (c == null || c.Mode != MsrWorkloadMode.SlaContinuous) return;
            float elapsed = c.StatementElapsedSec;
            if (elapsed > 1f && c.StatementAccruedCr > 0L)
            {
                float ratio = c.StatementHealthySec / elapsed;
                if (ratio >= 0.95f)
                {
                    int divCr = MsrCalendarAndMarketMath.ComputeCleanStatementDividend(c.StatementAccruedCr, c.BillingCadence, out int bonusXp);
                    if (isProRataMaturity)
                    {
                        float fullCadence = MsrCalendarAndMarketMath.GetCadenceDurationSeconds(c.BillingCadence);
                        bonusXp = Math.Max(1, Mathf.RoundToInt(bonusXp * Mathf.Clamp01(elapsed / Math.Max(1f, fullCadence))));
                    }
                    if (divCr > 0)
                    {
                        MsrHypervisorContext.AccountCredits += divCr;
                        c.TotalEarnedCredits += divCr;
                    }
                    if (bonusXp > 0)
                        AwardReputation(c.Path, bonusXp, countCompletion: false);
                }
            }
            c.StatementElapsedSec = 0f;
            c.StatementHealthySec = 0f;
            c.StatementAccruedCr = 0L;
        }

        public static int ComputeTermCompletionBonus(MsrActiveContract c)
        {
            if (c == null || c.Mode != MsrWorkloadMode.SlaContinuous || c.TermDays <= 0) return 0;
            float repYield = MsrGlobalMarketEngine.GetLiveReputationYieldMultiplier(c.Path);
            return MsrCalendarAndMarketMath.ComputeTermCompletionBonus(
                c.CurrentPayoutPerCycle, c.TermDays, c.LockedMarketRateMultiplier,
                repYield, MsrDifficultyProfile.EffectivePayoutMult, c.SlaHealth);
        }

        public static void CompleteMaturedTermOrRenew(MsrActiveContract c, List<MsrActiveContract> toRemove)
        {
            if (c == null) return;
            if (c.IsClearanceTrial)
            {
                c.Phase = MsrContractPhase.Completed;
                c.VolumeExtents.Clear();
                c.MigrationDestExtents.Clear();
                MsrTradingEngine.CompleteRouteCommissioning(c.ClearanceRouteId);
                AwardReputation(c.Path, c.ReputationReward, countCompletion: true);
                MsrTradingRouteDef route = MsrTradingCatalog.FindRoute(c.ClearanceRouteId);
                string routeLbl = route != null ? $"{route.FactionName} — {route.RouteTitle}" : c.ClearanceRouteId;
                RecordHistory(c, succeeded: true, repDelta: c.ReputationReward, $"COMMISSIONED: {routeLbl} Trade Clearance granted!");
                toRemove.Add(c);
                MsrHypervisorContext.StateRevision++;
                MsrHypervisorContext.RequestImmediateNetworkSync();
                return;
            }

            if (c.StatementElapsedSec >= 600f)
                SettleStatementPeriod(c, isProRataMaturity: true);

            int completionBonusCr = ComputeTermCompletionBonus(c);
            if (completionBonusCr > 0)
            {
                MsrHypervisorContext.AccountCredits += completionBonusCr;
                c.TotalEarnedCredits += completionBonusCr;
            }
            AwardReputation(c.Path, c.ReputationReward, countCompletion: true);
            string storySuffix = string.Empty;
            if (c.IsStoryArc && MsrStoryArcService.CompleteChapter(c.StoryChapterId, out MsrStoryArcChapterDef storyCh))
            {
                if (storyCh != null && !string.IsNullOrWhiteSpace(storyCh.CompletionNote))
                    storySuffix = $" — {storyCh.CompletionNote}";
            }

            if (c.RenewalState == MsrRenewalState.WillRenew && !c.EarlyBreakPenaltyApplied)
            {
                int oldTermIdx = c.RenewalsCompleted + 1;
                int nextDays = MsrCalendarAndMarketMath.ClampTermDays(c.RenewalProposedTermDays > 0 ? c.RenewalProposedTermDays : c.TermDays);
                float nextMkt = c.RenewalProposedMarketMult > 0.01f
                    ? c.RenewalProposedMarketMult
                    : MsrGlobalMarketEngine.GetPathMarketMultiplier(c.Path);

                RecordHistory(
                    c,
                    succeeded: true,
                    repDelta: c.ReputationReward,
                    $"RENEWED: Term #{oldTermIdx} completed (+{completionBonusCr:N0} Cr bonus) — rolled {nextDays}d @ {nextMkt:F2}x{storySuffix}");

                c.RenewalsCompleted++;
                c.TermDays = nextDays;
                c.ContractTermSeconds = nextDays * MsrCalendarAndMarketMath.ContractDaySeconds;
                c.TermElapsedSeconds = 0f;
                c.TermCleanDeliverySec = 0f;
                c.LockedMarketRateMultiplier = nextMkt;
                c.BillingCadence = MsrCalendarAndMarketMath.ResolveBillingCadence(nextDays);
                c.RenewalState = MsrRenewalState.None;
                c.RenewalProposedTermDays = 0;
                c.RenewalProposedMarketMult = 1.0f;
                c.StatementElapsedSec = 0f;
                c.StatementHealthySec = 0f;
                c.StatementAccruedCr = 0L;
                c.HealthNote = $"Renewed Term #{c.RenewalsCompleted + 1} ({nextDays}d @ {nextMkt:F2}x)";
                MsrHypervisorContext.StateRevision++;
                MsrHypervisorContext.RequestImmediateNetworkSync();
                return;
            }

            c.Phase = MsrContractPhase.Completed;
            c.VolumeExtents.Clear();
            c.MigrationDestExtents.Clear();
            RecordHistory(
                c,
                succeeded: true,
                repDelta: c.ReputationReward,
                $"MATURED: Term completed ({c.TermDays}d · +{completionBonusCr:N0} Cr completion bonus){storySuffix}");
            toRemove.Add(c);
            MsrHypervisorContext.StateRevision++;
            MsrHypervisorContext.RequestImmediateNetworkSync();
        }

        public static void ComputeEarlyTerminationPenalty(MsrActiveContract c, out int buyoutCr, out int repLoss)
        {
            if (c == null || c.Mode != MsrWorkloadMode.SlaContinuous || c.IsClearanceTrial)
            {
                buyoutCr = 0;
                repLoss = 0;
                return;
            }
            float termSec = c.ContractTermSeconds > 1f
                ? c.ContractTermSeconds
                : Math.Max(1, MsrCalendarAndMarketMath.InferLegacyActiveTermDays(c.Tier, c.IsDedicatedGroup)) * MsrCalendarAndMarketMath.ContractDaySeconds;
            float remSec = c.ContractTermSeconds > 1f ? c.TermRemainingSeconds : termSec;
            MsrCalendarAndMarketMath.ComputeEarlyTerminationPenalty(
                c.CurrentPayoutPerCycle, c.ReputationReward,
                termSec, remSec,
                c.LockedMarketRateMultiplier, MsrDifficultyProfile.EffectivePayoutMult,
                c.IsDedicatedGroup, c.StrictZeroThrottle, c.RequiresBlackBoxL2,
                out buyoutCr, out repLoss);
        }

        public static void ApplyEarlyTerminationBuyout(
            MsrActiveContract c,
            out int buyoutCr,
            out int repLost,
            out int oldRank,
            out int newRank)
        {
            ComputeEarlyTerminationPenalty(c, out buyoutCr, out repLost);
            MsrHypervisorContext.AccountCredits -= buyoutCr;
            c.TotalEarnedCredits -= buyoutCr;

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

            c.EarlyBreakPenaltyApplied = true;
            c.RenewalState = MsrRenewalState.None;
            string remDaysStr = MsrCalendarAndMarketMath.FormatDaysShort(c.TermRemainingSeconds);
            string rankTag = newRank < oldRank ? $" · Rank {oldRank}->{newRank}!" : string.Empty;
            RecordHistory(
                c,
                succeeded: false,
                repDelta: -repLost,
                $"EARLY BREAK: Buyout -{buyoutCr:N0} Cr · -{repLost} Rep ({remDaysStr} left){rankTag}");
        }

        public static void CompleteBatchContract(MsrActiveContract c, List<MsrActiveContract> toRemove)
        {
            c.Phase = MsrContractPhase.Completed;
            c.VolumeExtents.Clear();
            c.MigrationDestExtents.Clear();
            if (c.IsClearanceTrial)
            {
                MsrTradingEngine.CompleteRouteCommissioning(c.ClearanceRouteId);
                AwardReputation(c.Path, c.ReputationReward, countCompletion: true);
                MsrTradingRouteDef route = MsrTradingCatalog.FindRoute(c.ClearanceRouteId);
                string routeLbl = route != null ? $"{route.FactionName} — {route.RouteTitle}" : c.ClearanceRouteId;
                RecordHistory(c, succeeded: true, repDelta: c.ReputationReward, $"COMMISSIONED: {routeLbl} Trade Clearance granted!");
                toRemove.Add(c);
                return;
            }

            float effMarket = MsrGlobalMarketEngine.GetContractEffectiveRateMultiplier(c);
            int basePayout = Math.Max(1, Mathf.RoundToInt(c.CurrentPayoutPerCycle * effMarket * MsrDifficultyProfile.EffectivePayoutMult));
            bool expressBonus = c.BatchInitialDeadlineSeconds > 1f &&
                                c.BatchDeadlineRemainingSec >= c.BatchInitialDeadlineSeconds * 0.20f;
            int bonusCr = expressBonus ? Math.Max(1, Mathf.RoundToInt(basePayout * 0.12f)) : 0;
            int totalPayout = basePayout + bonusCr;
            MsrHypervisorContext.AccountCredits += totalPayout;
            c.TotalEarnedCredits += totalPayout;
            AwardReputation(c.Path, c.ReputationReward, countCompletion: true);
            string storySuffix = string.Empty;
            if (c.IsStoryArc && MsrStoryArcService.CompleteChapter(c.StoryChapterId, out MsrStoryArcChapterDef storyCh))
            {
                if (storyCh != null && !string.IsNullOrWhiteSpace(storyCh.CompletionNote))
                    storySuffix = $" — {storyCh.CompletionNote}";
            }
            string msg = expressBonus
                ? $"Batch completed (+{basePayout:N0} Cr + {bonusCr:N0} Cr Express Bonus){storySuffix}"
                : $"Batch completed (+{totalPayout:N0} Cr){storySuffix}";
            RecordHistory(c, succeeded: true, repDelta: c.ReputationReward, msg);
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
            float mult = MsrDifficultyProfile.EffectivePayoutMult;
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
            c.VolumeExtents.Clear();
            c.MigrationDestExtents.Clear();
            if (c.IsClearanceTrial)
            {
                chargedFine = 0;
                repLost = 0;
                oldRank = 1;
                newRank = 1;
                RecordHistory(c, succeeded: false, repDelta: 0, $"Qualification Trial failed: {reason} (retry anytime)");
                return;
            }

            ComputeActiveBreachPenalty(c, out int baseFine, out int baseRep);
            float sf = Mathf.Clamp(scaleFactor, 0.10f, 2.0f);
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

        /// <summary>
        /// Applies severe breach damages when live customer ZVOL data is destroyed (populated storage server dismantled,
        /// reckless SSD yank past VDEV fault tolerance, or unmonitored multi-SSD VDEV failure).
        /// Immediately terminates &amp; breaches contracts when a populated shelf is dismantled, on Strict/Black-Box/Batch/Archival
        /// contracts, or if the instant SLA shock collapses SLA Health to 0%. Otherwise hits hard with immediate credit fine,
        /// steep reputation loss (with Rank demotion check), and an instant SLA crash while requiring WAN Resync recovery.
        /// </summary>
        public static void ApplyStorageDataLossPenalty(
            MsrActiveContract c,
            MsrStorageDataLossCause cause,
            string hostName,
            out bool contractFailed,
            out int chargedFine,
            out int repLost)
        {
            contractFailed = false;
            chargedFine = 0;
            repLost = 0;
            if (c == null || c.Phase == MsrContractPhase.Completed || c.Phase == MsrContractPhase.Failed)
                return;

            // Clear pending Stage 2 failover/restore flags so deferred breach sweeps never double-punish this contract
            c.AwaitingReplicaFailover = false;
            c.IsReplicaLanRestore = false;
            c.ReplicaFailoverCutoverRemainingSec = 0f;

            string cleanHost = string.IsNullOrWhiteSpace(hostName) ? "Storage Server" : hostName;
            bool immediateFail = MsrStorageArrayMath.ShouldStorageDataLossFailContractImmediately(
                cause, c.Mode, c.Archetype, c.StrictZeroThrottle, c.BatchForbidInterruptions, c.RequiresBlackBoxL2);
            MsrStorageArrayMath.ComputeStorageDataLossPenaltyMultipliers(
                cause, immediateFail, out float fineScale, out float repScale, out float slaShock);

            // If an in-place SLA crash itself collapses remaining SLA Health to 0%, escalate cleanly to a single
            // immediate contract breach instead of double-fining across two ticks.
            if (!immediateFail && c.Mode == MsrWorkloadMode.SlaContinuous && (c.SlaHealth - slaShock) <= 0.001f)
            {
                immediateFail = true;
                fineScale = Math.Max(1.0f, fineScale);
                repScale = Math.Max(1.0f, repScale);
            }

            string prefix;
            switch (cause)
            {
                case MsrStorageDataLossCause.StorageHostDismantled:
                    prefix = $"CATASTROPHIC DATA LOSS: Storage server '{cleanHost}' dismantled with live ZVOL data";
                    break;
                case MsrStorageDataLossCause.RecklessDrivePull:
                    prefix = $"STORAGE DATA LOSS: Live SSDs pulled past VDEV fault tolerance on '{cleanHost}'";
                    break;
                default:
                    prefix = $"VDEV DATA LOSS: '{cleanHost}' exceeded SSD fault tolerance";
                    break;
            }

            if (immediateFail)
            {
                contractFailed = true;
                c.SlaHealth = 0f;
                c.HealthNote = prefix;
                ApplyContractBreachPenalty(c, fineScale, prefix, out chargedFine, out repLost, out _, out _);
                Debug.LogWarning($"[ModularServerRack] {prefix} -> Contract '{c.Title}' FAILED (Fine -{chargedFine:N0} Cr, -{repLost} Rep).");
                return;
            }

            c.SlaHealth = Math.Max(0f, c.SlaHealth - slaShock);
            string rankSuffix = string.Empty;
            if (!c.IsClearanceTrial)
            {
                ComputeActiveBreachPenalty(c, out int baseFine, out int baseRep);
                chargedFine = Math.Max(150, Mathf.RoundToInt(baseFine * fineScale));
                repLost = Math.Max(12, Mathf.RoundToInt(baseRep * repScale));

                MsrHypervisorContext.AccountCredits -= chargedFine;
                c.TotalEarnedCredits -= chargedFine;

                int idx = (int)c.Path;
                if (idx >= 0 && idx < MsrHypervisorContext.Reputations.Length)
                {
                    int oldRank = MsrHypervisorContext.Reputations[idx].Rank;
                    MsrHypervisorContext.Reputations[idx].Xp = Math.Max(0, MsrHypervisorContext.Reputations[idx].Xp - repLost);
                    int newRank = MsrHypervisorContext.Reputations[idx].Rank;
                    if (newRank < oldRank)
                    {
                        DemoteOverRankOffersForPath(c.Path, newRank);
                        rankSuffix = $" · Rank {oldRank}->{newRank}!";
                    }
                }
            }

            string detail = c.IsClearanceTrial
                ? $"{prefix} · -{slaShock:F0}% SLA (Resync from WAN required)"
                : $"{prefix} · Fine -{chargedFine:N0} Cr · -{repLost} Rep{rankSuffix} · -{slaShock:F0}% SLA (Resync from WAN required)";
            c.HealthNote = detail;
            RecordHistory(c, succeeded: false, repDelta: -repLost, detail);
            Debug.LogWarning($"[ModularServerRack] {detail} on contract '{c.Title}'.");
        }

        private static void DemoteOverRankOffersForPath(MsrHostingPathKind path, int newRank)
        {
            HashSet<string> excluded = MsrHypervisorContext.BuildExcludedOfferTitles(includeAvailableOffers: true);
            int allowedTier = MsrContractTierGate.GetMaxUnlockedTierForPath(path);
            for (int i = 0; i < MsrHypervisorContext.AvailableOffers.Count; i++)
            {
                MsrContractOffer o = MsrHypervisorContext.AvailableOffers[i];
                if (!o.IsStoryArc && o.Path == path && o.Tier > allowedTier)
                {
                    int repTier = Math.Min(allowedTier, MsrContractGenerator.PickTierForRank(allowedTier, path, MsrHypervisorContext.Rng, preferEntry: true));
                    MsrContractSize repSize = (o.IsDedicatedGroup && allowedTier >= 2)
                        ? MsrContractSize.DedicatedGroup
                        : MsrContractGenerator.PickSharedSizeForRank(allowedTier, MsrHypervisorContext.Rng, preferCompact: true);
                    int finalRepTier = repSize == MsrContractSize.DedicatedGroup ? Mathf.Clamp(repTier, 2, allowedTier) : Math.Max(1, repTier);
                    MsrContractOffer replacement = MsrContractGenerator.CreateOffer(
                        path, finalRepTier, MsrHypervisorContext.NextOfferId++, MsrHypervisorContext.Rng, excluded, repSize);
                    float winSec = MsrTenderBoardService.RollWindowSeconds(replacement, MsrHypervisorContext.Rng);
                    replacement.TotalWindowSec = winSec;
                    replacement.RemainingWindowSec = winSec;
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
            int scaledXp = MsrDifficultyProfile.ScaleReputationXp(xp);
            MsrHypervisorContext.Reputations[idx].Xp = Math.Min(MsrPathReputation.MaxXp, MsrHypervisorContext.Reputations[idx].Xp + Math.Max(0, scaledXp));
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
