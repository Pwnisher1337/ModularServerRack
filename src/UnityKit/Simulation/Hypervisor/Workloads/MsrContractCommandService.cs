using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using ModularServerRack.UI;
using UnityEngine;

namespace ModularServerRack.Simulation
{
    /// <summary>
    /// Authoritative player/RPC command handlers (offer refresh, accept, migrate,
    /// evacuate, change-order resolution, contract termination, and credit card transactions).
    /// </summary>
    internal static class MsrContractCommandService
    {
        public static void EnsureOffersPopulated()
        {
            if (MsrHypervisorContext.AvailableOffers.Count == 0)
            {
                MsrHypervisorContext.AvailableOffers.AddRange(MsrContractGenerator.GenerateOfferBoard(
                    MsrHypervisorContext.Reputations,
                    ref MsrHypervisorContext.NextOfferId,
                    MsrHypervisorContext.Rng,
                    MsrHypervisorContext.BuildExcludedOfferTitles(includeAvailableOffers: false)));
                MsrHypervisorContext.OfferRefreshTimer = MsrHypervisorEngine.OfferRefreshIntervalSec;
                MsrHypervisorContext.StateRevision++;
                return;
            }

            // Seamlessly top up Dedicated Group offers when loading a pre-Contract-Size save
            bool hasDedicated = false;
            for (int i = 0; i < MsrHypervisorContext.AvailableOffers.Count; i++)
                if (MsrHypervisorContext.AvailableOffers[i].IsDedicatedGroup) { hasDedicated = true; break; }
            if (!hasDedicated && GameManager.RunSimulation)
            {
                HashSet<string> excluded = MsrHypervisorContext.BuildExcludedOfferTitles(includeAvailableOffers: true);
                var paths = new[] { MsrHostingPathKind.CloudVms, MsrHostingPathKind.AiTrainingHosting, MsrHostingPathKind.ColdStorage, MsrHostingPathKind.FinancialTrading };
                for (int i = 0; i < paths.Length; i++)
                {
                    int rank = MsrHypervisorContext.GetReputationRank(paths[i]);
                    int tier = MsrContractGenerator.PickTierForRank(rank, paths[i], MsrHypervisorContext.Rng, preferEntry: false);
                    MsrContractOffer ded = MsrContractGenerator.CreateOffer(
                        paths[i], tier, MsrHypervisorContext.NextOfferId++, MsrHypervisorContext.Rng, excluded, MsrContractSize.DedicatedGroup);
                    MsrHypervisorContext.AvailableOffers.Add(ded);
                    excluded.Add(ded.Title);
                }
                MsrHypervisorContext.StateRevision++;
            }
        }

        public static void RefreshOffersNow()
        {
            MsrHypervisorContext.AvailableOffers.Clear();
            MsrHypervisorContext.AvailableOffers.AddRange(MsrContractGenerator.GenerateOfferBoard(
                MsrHypervisorContext.Reputations,
                ref MsrHypervisorContext.NextOfferId,
                MsrHypervisorContext.Rng,
                MsrHypervisorContext.BuildExcludedOfferTitles(includeAvailableOffers: false)));
            MsrHypervisorContext.OfferRefreshTimer = MsrHypervisorEngine.OfferRefreshIntervalSec;
            MsrHypervisorContext.StateRevision++;
        }

        public static void RefreshOffersWithSeed(int seed)
        {
            if (seed != 0 && seed == MsrHypervisorContext.LastOfferRefreshSeed) return;
            MsrHypervisorContext.LastOfferRefreshSeed = seed;
            var seededRng = new System.Random(seed != 0 ? seed : Environment.TickCount);
            MsrHypervisorContext.AvailableOffers.Clear();
            MsrHypervisorContext.AvailableOffers.AddRange(MsrContractGenerator.GenerateOfferBoard(
                MsrHypervisorContext.Reputations,
                ref MsrHypervisorContext.NextOfferId,
                seededRng,
                MsrHypervisorContext.BuildExcludedOfferTitles(includeAvailableOffers: false)));
            MsrHypervisorContext.OfferRefreshTimer = MsrHypervisorEngine.OfferRefreshIntervalSec;
            MsrHypervisorContext.StateRevision++;
        }

        public static bool AcceptOffer(MsrNetworkSnapshot snap, int offerId, string groupName, out string feedback)
        {
            EnsureOffersPopulated();
            MsrContractOffer offer = null;
            int offerIdx = -1;
            for (int i = 0; i < MsrHypervisorContext.AvailableOffers.Count; i++)
            {
                if (MsrHypervisorContext.AvailableOffers[i].OfferId == offerId)
                {
                    offer = MsrHypervisorContext.AvailableOffers[i];
                    offerIdx = i;
                    break;
                }
            }
            if (offer == null)
            {
                feedback = "Contract offer already accepted or expired.";
                return false;
            }

            string cleanGroup = MsrServerGroups.SanitizeGroupName(groupName);
            if (!MsrGroupAdmissionService.CanAcceptOffer(snap, offer, cleanGroup, out string reason))
            {
                feedback = reason;
                return false;
            }

            long anchorRackId = FindGroupAnchorRackId(snap, cleanGroup);
            int contractId = MsrHypervisorContext.NextContractId++;
            var usedPrefixes = MsrHypervisorContext.CollectActiveDeploymentPrefixes();
            string deployPrefix = MsrContractGenerator.BuildDeploymentPrefix(offer.ClientName, offer.Title, contractId, usedPrefixes);
            var active = new MsrActiveContract
            {
                ContractId = contractId,
                ClientName = offer.ClientName,
                Title = offer.Title,
                VmPrefix = deployPrefix,
                Path = offer.Path,
                Mode = offer.Mode,
                Tier = offer.Tier,
                Size = offer.Size,
                DiurnalProfile = offer.DiurnalProfile,
                MinGroupComputeHosts = offer.MinGroupComputeHosts,
                MinGroupCpuCores = offer.MinGroupCpuCores,
                MinGroupRamGb = offer.MinGroupRamGb,
                MinGroupGpuTflops = offer.MinGroupGpuTflops,
                MinGroupGpuVramGb = offer.MinGroupGpuVramGb,
                MinGroupStorageTb = offer.MinGroupStorageTb,
                MinGroupStorageIoGbps = offer.MinGroupStorageIoGbps,
                MaxGroupOvercommitRatio = offer.MaxGroupOvercommitRatio,
                DynamicOrchestratorTimerSec = 50f + MsrHypervisorContext.Rng.Next(35),
                DynamicTargetLoadFrac = MsrLivingVmSim.EvaluateDedicatedTargetLoadFrac(
                    offer.DiurnalProfile, contractId, MsrHypervisorContext.GetNormalizedTimeOfDay01(), 0f),
                GroupName = cleanGroup,
                AnchorRackRefId = anchorRackId,
                AutoApproveScaling = false,
                MinVms = offer.MinVms,
                MaxVms = offer.MaxVms,
                MinExtraStorageTb = offer.MinExtraStorageTb,
                MaxExtraStorageTb = offer.MaxExtraStorageTb,
                CurrentExtraStorageTb = offer.StartExtraStorageTb,
                VmCpuCores = offer.VmCpuCores,
                VmRamGb = offer.VmRamGb,
                VmGpuTflops = offer.VmGpuTflops,
                VmGpuVramGb = offer.VmGpuVramGb,
                VmStorageTb = offer.VmStorageTb,
                VmStorageIoGbps = offer.VmStorageIoGbps,
                VmWanGbps = offer.VmWanGbps,
                MinWanTier = offer.MinWanTier,
                RequiresPinFirewall = offer.RequiresPinFirewall,
                RequiresBlackBoxL2 = offer.RequiresBlackBoxL2,
                StrictZeroThrottle = offer.StrictZeroThrottle,
                ExpansionVmDownloadGb = offer.ExpansionVmDownloadGb,
                UploadResultGb = offer.UploadResultGb,
                Phase = MsrContractPhase.Downloading,
                SlaHealth = 100f,
                TransferTotalGb = Math.Max(1f, offer.InitialDownloadGb),
                TransferDoneGb = 0f,
                BatchTotalUnits = offer.BatchComputeWorkUnits,
                BatchProgressUnits = 0f,
                BatchDeadlineRemainingSec = offer.BatchDeadlineSeconds,
                BasePayoutPerCycle = offer.PayoutPerCycle,
                CurrentPayoutPerCycle = offer.PayoutPerCycle,
                ReputationReward = offer.ReputationReward,
                NextScalingTimerSec = 360f + MsrHypervisorContext.Rng.Next(240),
                HealthNote = "Downloading initial VM images over WAN..."
            };

            for (int v = 0; v < offer.StartVms; v++)
            {
                active.Vms.Add(CreateVmFromTemplate(active, MsrVmStatus.Downloading, downloadGb: 0f));
            }

            MsrHypervisorContext.ActiveContracts.Add(active);
            MsrHypervisorContext.AvailableOffers.RemoveAt(offerIdx);

            // Immediately replenish one fresh non-duplicate offer (preserving Dedicated vs Shared slot!)
            int rank = MsrHypervisorContext.GetReputationRank(offer.Path);
            int nextTier = MsrContractGenerator.PickTierForRank(rank, offer.Path, MsrHypervisorContext.Rng, preferEntry: false);
            MsrContractSize nextSize = offer.IsDedicatedGroup
                ? MsrContractSize.DedicatedGroup
                : MsrContractGenerator.PickSharedSizeForRank(rank, MsrHypervisorContext.Rng, preferCompact: false);
            MsrHypervisorContext.AvailableOffers.Add(MsrContractGenerator.CreateOffer(
                offer.Path, nextTier, MsrHypervisorContext.NextOfferId++, MsrHypervisorContext.Rng,
                MsrHypervisorContext.BuildExcludedOfferTitles(includeAvailableOffers: true), nextSize));

            MsrHypervisorContext.StateRevision++;
            feedback = $"Accepted '{active.Title}' onto '{cleanGroup}' — downloading {active.TransferTotalGb:F1} GB...";
            return true;
        }

        public static bool StartContractMigration(MsrNetworkSnapshot snap, int contractId, string destGroup, out string feedback)
        {
            MsrActiveContract c = MsrHypervisorContext.FindActiveContract(contractId);
            if (c == null)
            {
                feedback = "Contract not found.";
                return false;
            }
            string cleanDest = MsrServerGroups.SanitizeGroupName(destGroup);
            if (!MsrGroupAdmissionService.CanMigrateContractTo(snap, c, cleanDest, out string reason))
            {
                feedback = reason;
                return false;
            }

            c.Phase = MsrContractPhase.Migrating;
            c.MigratingToGroup = cleanDest;
            c.MigrationTotalGb = c.ComputeMigrationPayloadGb();
            c.MigrationDoneGb = 0f;
            c.LastMigrationRateGBps = 0f;
            c.MigrationBottleneck = "Initializing...";
            c.HealthNote = $"Live migrating to '{cleanDest}'";
            for (int i = 0; i < c.Vms.Count; i++)
                if (c.Vms[i].Status == MsrVmStatus.Running)
                    c.Vms[i].Status = MsrVmStatus.Migrating;

            MsrHypervisorContext.StateRevision++;
            feedback = $"Live migrating '{c.Title}' ({c.MigrationTotalGb:F0} GB) -> '{cleanDest}'.";
            return true;
        }

        public static int EvacuateGroup(MsrNetworkSnapshot snap, string srcGroup, string destGroup, out string feedback)
        {
            string cleanSrc = MsrServerGroups.SanitizeGroupName(srcGroup);
            string cleanDst = MsrServerGroups.SanitizeGroupName(destGroup);
            if (string.IsNullOrEmpty(cleanSrc) || string.IsNullOrEmpty(cleanDst) ||
                string.Equals(cleanSrc, cleanDst, StringComparison.OrdinalIgnoreCase))
            {
                feedback = "Choose a different destination Group.";
                return 0;
            }

            int started = 0;
            string lastErr = string.Empty;
            List<MsrActiveContract> list = MsrHypervisorContext.GetContractsForSnapshot(snap);
            for (int i = 0; i < list.Count; i++)
            {
                MsrActiveContract c = list[i];
                if (!string.Equals(c.GroupName, cleanSrc, StringComparison.OrdinalIgnoreCase)) continue;
                if (c.Phase != MsrContractPhase.Running) continue;
                if (StartContractMigration(snap, c.ContractId, cleanDst, out string err))
                    started++;
                else
                    lastErr = err;
            }

            feedback = started > 0
                ? $"Started live migration of {started} contract(s) from '{cleanSrc}' -> '{cleanDst}'."
                : (string.IsNullOrEmpty(lastErr) ? $"No running contracts in '{cleanSrc}' to evacuate." : $"Evacuation blocked: {lastErr}");
            return started;
        }

        public static bool ResolveChangeOrder(MsrNetworkSnapshot snap, int contractId, int expectedOrderId, bool approve, out string feedback)
        {
            MsrActiveContract c = MsrHypervisorContext.FindActiveContract(contractId);
            if (c == null || c.PendingOrder == null)
            {
                feedback = "No pending Change Order on this contract.";
                return false;
            }
            if (expectedOrderId > 0 && c.PendingOrder.OrderId != expectedOrderId)
            {
                feedback = "Change Order already processed.";
                return false;
            }

            MsrChangeOrder ord = c.PendingOrder;
            if (!approve)
            {
                if (ord.IsScaleDown)
                {
                    // Customer always reclaims scale-down capacity when declined or expired
                    ApplyScaleDown(c, ord);
                    feedback = $"Released {Math.Abs(ord.DeltaVms)} VM(s) / {Math.Abs(ord.DeltaExtraStorageTb):F0} TB per customer scale-down.";
                }
                else
                {
                    c.PendingOrder = null;
                    c.NextScalingTimerSec = NextScalingCooldownSec();
                    feedback = $"Declined expansion for '{c.Title}'.";
                }
                MsrHypervisorContext.StateRevision++;
                return true;
            }

            if (ord.IsScaleDown)
            {
                ApplyScaleDown(c, ord);
                MsrHypervisorContext.StateRevision++;
                feedback = $"Approved scale-down on '{c.Title}'.";
                return true;
            }

            if (!MsrGroupAdmissionService.CanApproveChangeOrder(snap, c, out string reason))
            {
                feedback = reason;
                return false;
            }

            ApplyScaleUp(c, ord);
            MsrHypervisorContext.StateRevision++;
            feedback = $"Approved expansion on '{c.Title}' — downloading new capacity over WAN.";
            return true;
        }

        public static void SetAutoApprove(int contractId, bool enabled)
        {
            MsrActiveContract c = MsrHypervisorContext.FindActiveContract(contractId);
            if (c == null) return;
            c.AutoApproveScaling = enabled;
            MsrHypervisorContext.StateRevision++;
        }

        public static bool CancelContract(int contractId, out string feedback, bool forceImmediate = false)
        {
            for (int i = 0; i < MsrHypervisorContext.ActiveContracts.Count; i++)
            {
                if (MsrHypervisorContext.ActiveContracts[i].ContractId == contractId)
                {
                    MsrActiveContract c = MsrHypervisorContext.ActiveContracts[i];

                    // Long-term SLA hosting contracts enter a two-stage Termination:
                    // Stage 1: Mandatory Notice Period (5-12 min by Tier) — VMs keep running & SLA still counts!
                    // Stage 2: WAN Data Export + staggered VM shutdown once Notice Period finishes.
                    bool needsOffboard = !forceImmediate &&
                                         c.Mode == MsrWorkloadMode.SlaContinuous &&
                                         (c.Phase == MsrContractPhase.Running || c.Phase == MsrContractPhase.Migrating);
                    if (needsOffboard)
                    {
                        float offboardGb = c.ComputeOffboardPayloadGb();
                        float noticeSec = MsrHypervisorContext.ComputeOffboardNoticeSeconds(c.Tier);
                        c.Phase = MsrContractPhase.Terminating;
                        c.PendingOrder = null;
                        c.MigratingToGroup = string.Empty;
                        c.MigrationTotalGb = 0f;
                        c.MigrationDoneGb = 0f;
                        c.OffboardNoticeTotalSec = noticeSec;
                        c.OffboardNoticeRemainingSec = noticeSec;
                        c.TransferTotalGb = offboardGb;
                        c.TransferDoneGb = 0f;
                        c.LastTransferRateGBps = 0f;
                        c.TransferBottleneck = "Waiting for notice period...";
                        c.BatchDeadlineRemainingSec = Mathf.Clamp(offboardGb * 12f + 120f, 180f, 480f);
                        c.NextScalingTimerSec = Math.Max(1, c.Vms.Count); // stores initial VM count for staggered shutdown!
                        int noticeMin = Mathf.RoundToInt(noticeSec / 60f);
                        c.HealthNote = $"Notice period ({noticeMin}m) — VMs remain live & SLA active until WAN export begins";
                        MsrHypervisorContext.StateRevision++;
                        feedback = $"Served {noticeMin}m termination notice for '{c.Title}' — keep SLA >= 80% during notice for 0 Cr exit.";
                        return true;
                    }

                    MsrHypervisorContext.ActiveContracts.RemoveAt(i);

                    // Determine penalty tier:
                    // - Force-cut during offboarding or active SLA, or abandoning an active Batch job -> FULL breach penalty
                    // - Cancelling during initial WAN Download -> free within 20 s grace window, 25% fee after
                    bool forcedActiveSla = c.Phase == MsrContractPhase.Terminating ||
                                           (forceImmediate && c.Mode == MsrWorkloadMode.SlaContinuous &&
                                            (c.Phase == MsrContractPhase.Running || c.Phase == MsrContractPhase.Migrating));
                    bool abandonedBatch = c.Mode == MsrWorkloadMode.BatchJob &&
                                          (c.Phase == MsrContractPhase.Running ||
                                           c.Phase == MsrContractPhase.Migrating ||
                                           c.Phase == MsrContractPhase.Uploading);

                    if (forcedActiveSla || abandonedBatch)
                    {
                        string reason = forcedActiveSla
                            ? "Force-cut before customer offboard completed"
                            : "Batch job abandoned by operator";
                        MsrContractBillingService.ApplyContractBreachPenalty(
                            c, 1.0f, reason, out int fine, out int repLost, out int oldRank, out int newRank);
                        MsrHypervisorContext.StateRevision++;
                        string rankTag = newRank < oldRank ? $" · Rank {oldRank}->{newRank}!" : string.Empty;
                        feedback = $"{(forcedActiveSla ? "Force-cut" : "Abandoned")} '{c.Title}' — Fine -{fine:N0} Cr, -{repLost} Rep{rankTag}";
                        return true;
                    }

                    if (c.Phase == MsrContractPhase.Downloading && c.AgeSeconds >= MsrHypervisorEngine.DownloadFreeCancelGraceSec)
                    {
                        MsrContractBillingService.ApplyContractBreachPenalty(
                            c, 0.25f, "Cancelled mid-download", out int fine, out int repLost, out int oldRank, out int newRank);
                        MsrHypervisorContext.StateRevision++;
                        string rankTag = newRank < oldRank ? $" · Rank {oldRank}->{newRank}!" : string.Empty;
                        feedback = $"Cancelled '{c.Title}' mid-download — Fee -{fine:N0} Cr, -{repLost} Rep{rankTag}";
                        return true;
                    }

                    MsrContractBillingService.RecordHistory(c, succeeded: false, repDelta: 0, "Cancelled during grace window (0 Cr fine)");
                    MsrHypervisorContext.StateRevision++;
                    feedback = $"Cancelled '{c.Title}' within grace window (0 Cr fine).";
                    return true;
                }
            }
            feedback = "Contract not found.";
            return false;
        }

        /// <summary>
        /// Idempotently withdraws up to requestedAmount from AccountCredits onto one or more
        /// vanilla Stationeers CreditCards (capped at CreditCard.MAX_CURRENCY = 100,000 Cr per card).
        /// Deduplicated by txId so echoed MotherboardCommand RPCs in multiplayer never double-pay!
        /// </summary>
        public static bool ExecuteCardPayout(
            int txId, long requestedAmount, long[] cardRefIds, out long totalPaid, out int cardsCredited, out string feedback)
        {
            totalPaid = 0L;
            cardsCredited = 0;
            feedback = string.Empty;

            if (txId != 0 && !MsrHypervisorContext.ProcessedPayoutTxIds.Add(txId))
                return false; // Already applied (e.g. multiplayer RPC echo)

            if (MsrHypervisorContext.AccountCredits < 0L)
            {
                feedback = $"Account has {-MsrHypervisorContext.AccountCredits:N0} Cr in SLA breach debt — earn Credits to clear debt before withdrawing.";
                return false;
            }
            if (MsrHypervisorContext.AccountCredits == 0L)
            {
                feedback = "No Datacenter Account Credits available to withdraw.";
                return false;
            }
            if (requestedAmount <= 0L || cardRefIds == null || cardRefIds.Length == 0)
            {
                feedback = "No target Credit Card selected.";
                return false;
            }

            long remaining = Math.Min(requestedAmount, MsrHypervisorContext.AccountCredits);
            var usedCardIds = new HashSet<long>();

            for (int i = 0; i < cardRefIds.Length && remaining > 0L && MsrHypervisorContext.AccountCredits > 0L; i++)
            {
                long id = cardRefIds[i];
                if (id == 0L || !usedCardIds.Add(id)) continue;
                if (!Thing.TryFind(id, out Thing thing) || !(thing is CreditCard card) || card.IsBeingDestroyed)
                    continue;

                int room = Mathf.Max(0, CreditCard.MAX_CURRENCY - Mathf.CeilToInt(card.Currency - 0.001f));
                if (room <= 0) continue;

                long transfer = Math.Min(remaining, Math.Min(MsrHypervisorContext.AccountCredits, (long)room));
                if (transfer <= 0L) continue;

                MsrHypervisorContext.AccountCredits -= transfer;
                card.Currency = Mathf.Min(CreditCard.MAX_CURRENCY, card.Currency + transfer);
                remaining -= transfer;
                totalPaid += transfer;
                cardsCredited++;
            }

            if (totalPaid > 0L)
            {
                MsrHypervisorContext.StateRevision++;
                feedback = cardsCredited == 1
                    ? $"Paid out {totalPaid:N0} Cr to Credit Card."
                    : $"Paid out {totalPaid:N0} Cr across {cardsCredited} Credit Cards.";
                return true;
            }

            feedback = "Selected Credit Card(s) are already at the 100,000 Cr cap.";
            return false;
        }

        /// <summary>
        /// Idempotently pays off outstanding negative AccountCredits (SLA breach debt) IN FULL from one or more
        /// carried vanilla Stationeers CreditCards. Atomic: validates that total balance covers full debt before
        /// deducting a single credit, and deduplicates by txId so multiplayer RPC echoes never double-charge!
        /// </summary>
        public static bool ExecuteCardDebtPayment(
            int txId, long[] cardRefIds, out long totalPaid, out int cardsDebited, out string feedback)
        {
            totalPaid = 0L;
            cardsDebited = 0;
            feedback = string.Empty;

            if (txId != 0 && !MsrHypervisorContext.ProcessedPayoutTxIds.Add(txId))
                return false; // Already applied (e.g. multiplayer RPC echo)

            if (MsrHypervisorContext.AccountCredits >= 0L)
            {
                feedback = "No SLA breach debt to pay.";
                return false;
            }
            if (cardRefIds == null || cardRefIds.Length == 0)
            {
                feedback = "No Credit Card selected.";
                return false;
            }

            long debtOwed = -MsrHypervisorContext.AccountCredits;
            var validCards = new List<CreditCard>(cardRefIds.Length);
            var seenIds = new HashSet<long>();
            long totalAvailable = 0L;

            // Pass 1: Verify server-authoritative balances cover full debt before touching any card
            for (int i = 0; i < cardRefIds.Length; i++)
            {
                long id = cardRefIds[i];
                if (id == 0L || !seenIds.Add(id)) continue;
                if (!Thing.TryFind(id, out Thing thing) || !(thing is CreditCard card) || card.IsBeingDestroyed)
                    continue;

                int bal = Math.Max(0, Mathf.FloorToInt(card.Currency + 0.001f));
                if (bal <= 0) continue;
                validCards.Add(card);
                totalAvailable += bal;
            }

            if (totalAvailable < debtOwed)
            {
                feedback = $"Insufficient balance on Credit Card(s): {totalAvailable:N0} / {debtOwed:N0} Cr needed to pay debt in full.";
                return false;
            }

            // Pass 2: Deduct exact debtOwed across the validated cards and zero out AccountCredits
            long remaining = debtOwed;
            for (int i = 0; i < validCards.Count && remaining > 0L; i++)
            {
                CreditCard card = validCards[i];
                int bal = Math.Max(0, Mathf.FloorToInt(card.Currency + 0.001f));
                long take = Math.Min(remaining, (long)bal);
                if (take <= 0L) continue;

                card.Currency = Mathf.Max(0f, card.Currency - take);
                remaining -= take;
                totalPaid += take;
                cardsDebited++;
            }

            MsrHypervisorContext.AccountCredits += totalPaid;
            MsrHypervisorContext.StateRevision++;
            feedback = cardsDebited == 1
                ? $"Paid {totalPaid:N0} Cr SLA debt in full from Credit Card."
                : $"Paid {totalPaid:N0} Cr SLA debt in full across {cardsDebited} Credit Cards.";
            return true;
        }

        public static void ApplyScaleUp(MsrActiveContract c, MsrChangeOrder ord)
        {
            int addVms = Math.Max(0, ord.DeltaVms);
            float dlPerVm = Math.Max(1f, c.ExpansionVmDownloadGb);
            for (int i = 0; i < addVms; i++)
                c.Vms.Add(CreateVmFromTemplate(c, MsrVmStatus.Downloading, downloadGb: dlPerVm));

            if (ord.DeltaExtraStorageTb > 0.01f)
            {
                float prevExtra = c.CurrentExtraStorageTb;
                c.CurrentExtraStorageTb = Mathf.Min(c.MaxExtraStorageTb, c.CurrentExtraStorageTb + ord.DeltaExtraStorageTb);
                MsrLivingVmSim.OnExtraStorageChanged(c, prevExtra);
                // If storage-only expansion (no new VMs), attach a compressed ingest stream to VM[0]
                if (addVms == 0 && c.Vms.Count > 0)
                {
                    c.Vms[0].DownloadTotalGb = Mathf.Clamp(ord.DeltaExtraStorageTb * 0.18f, 1.5f, 320f);
                    c.Vms[0].DownloadDoneGb = 0f;
                    c.Vms[0].Status = MsrVmStatus.Downloading;
                }
            }

            c.CurrentPayoutPerCycle = Math.Max(5, c.CurrentPayoutPerCycle + ord.DeltaPayoutPerCycle);
            c.PendingOrder = null;
            c.NextScalingTimerSec = NextScalingCooldownSec();
        }

        public static void ApplyScaleDown(MsrActiveContract c, MsrChangeOrder ord)
        {
            int removeVms = Math.Max(0, -ord.DeltaVms);
            int activeLeft = c.ActiveVmCount;
            int marked = 0;

            MsrContractGenerator.GetTopologyRoles(c.Path, c.Title, out _, out string[] scaleRoles);
            var scaleRoleSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (scaleRoles != null)
            {
                for (int r = 0; r < scaleRoles.Length; r++)
                    scaleRoleSet.Add(scaleRoles[r]);
            }

            // Pass 0: drain scale-role worker replicas first (preserves core lb/auth/db/ctrl nodes!)
            // Pass 1: drain any non-Control nodes next; Pass 2: fallback to any remaining node above MinVms.
            for (int pass = 0; pass < 3 && marked < removeVms && activeLeft > c.MinVms; pass++)
            {
                for (int i = c.Vms.Count - 1; i >= 0 && marked < removeVms && activeLeft > c.MinVms; i--)
                {
                    MsrVmInstance vm = c.Vms[i];
                    if (vm.Status == MsrVmStatus.ShuttingDown) continue;

                    string role = MsrContractGenerator.ExtractRoleFromVmName(vm.Name);
                    MsrVmClass cls = MsrContractGenerator.GetEffectiveVmClass(vm.Name, vm.GpuTflops);
                    if (pass == 0 && !scaleRoleSet.Contains(role)) continue;
                    if (pass == 1 && cls == MsrVmClass.Control) continue;

                    vm.Status = MsrVmStatus.ShuttingDown;
                    vm.LifecycleProgress = 0f;
                    vm.LifecycleDurationSec = 3.5f + marked * 1.2f;
                    vm.StatusNote = "Draining sessions 0%";
                    marked++;
                    activeLeft--;
                }
            }

            if (ord.DeltaExtraStorageTb < -0.01f)
            {
                float prevExtra = c.CurrentExtraStorageTb;
                c.CurrentExtraStorageTb = Mathf.Max(c.MinExtraStorageTb, c.CurrentExtraStorageTb + ord.DeltaExtraStorageTb);
                MsrLivingVmSim.OnExtraStorageChanged(c, prevExtra);
            }

            c.CurrentPayoutPerCycle = Math.Max(5, c.CurrentPayoutPerCycle + ord.DeltaPayoutPerCycle);
            c.PendingOrder = null;
            c.NextScalingTimerSec = NextScalingCooldownSec();
        }

        public static float NextScalingCooldownSec()
        {
            // Slower Stationeers-paced cadence: 8-15 minutes between client scaling orders
            return 480f + MsrHypervisorContext.Rng.Next(420);
        }

        public static MsrVmInstance CreateVmFromTemplate(MsrActiveContract c, MsrVmStatus initialStatus, float downloadGb)
        {
            int slotIndex = Math.Max(0, c.NextVmSequence - 1);
            string vmName = MsrContractGenerator.NextTopologyVmName(c);
            string role = MsrContractGenerator.ExtractRoleFromVmName(vmName);
            MsrVmSpec spec = MsrContractGenerator.ComputeVmSpecForActiveSlot(c, slotIndex, role);
            var vm = new MsrVmInstance
            {
                VmId = MsrHypervisorContext.NextVmId++,
                Name = vmName,
                CpuCores = spec.CpuCores,
                RamGb = spec.RamGb,
                GpuTflops = spec.GpuTflops,
                GpuVramGb = spec.GpuVramGb,
                StorageTb = spec.StorageTb,
                StorageIoGbps = spec.StorageIoGbps,
                WanGbps = spec.WanGbps,
                Status = initialStatus,
                StatusNote = initialStatus == MsrVmStatus.Downloading ? "Downloading image" : string.Empty,
                DownloadTotalGb = downloadGb,
                DownloadDoneGb = 0f
            };
            if (initialStatus != MsrVmStatus.Downloading)
                MsrLivingVmSim.InitSpawnedVmStorage(c, vm);
            return vm;
        }

        private static long FindGroupAnchorRackId(MsrNetworkSnapshot snap, string groupName)
        {
            if (snap == null) return 0L;
            long scopeId = MsrHypervisorContext.GetNetworkScopeId(snap);
            if (scopeId > 0L) return scopeId;
            for (int i = 0; i < snap.Groups.Count; i++)
            {
                if (string.Equals(snap.Groups[i].GroupName, groupName, StringComparison.OrdinalIgnoreCase) &&
                    snap.Groups[i].Members.Count > 0)
                    return snap.Groups[i].Members[0].Rack.ReferenceId;
            }
            return snap.Racks.Count > 0 ? snap.Racks[0].ReferenceId : 0L;
        }
    }
}
