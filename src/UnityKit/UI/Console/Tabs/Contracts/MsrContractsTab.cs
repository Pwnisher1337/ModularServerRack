using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Tab 6: Client Contracts hub orchestrating the top KPI summary, slim Credit Card payout
    /// / SLA debt bar, and modular Master–Detail Active Contracts, Available Offers Deal Sheet,
    /// and Global Market &amp; Standing sub-views.
    /// </summary>
    internal sealed class MsrContractsTab : IMsrConsoleTab
    {
        private readonly MsrCreditCardBarView _creditCardBar = new MsrCreditCardBarView();
        private readonly MsrActiveContractsView _activeView = new MsrActiveContractsView();
        private readonly MsrContractOffersView _offersView = new MsrContractOffersView();
        private readonly MsrContractMarketAndRepView _marketRepView = new MsrContractMarketAndRepView();
        private readonly List<MsrActiveContract> _scopedContracts = new List<MsrActiveContract>(32);
        private MsrTimedBanner _feedback;

        public MsrConsoleTabId Id => MsrConsoleTabId.Contracts;

        public bool IsVisible(MsrConsoleContext ctx) => true;

        private List<MsrActiveContract> CollectScopedContracts(MsrConsoleContext ctx)
        {
            _scopedContracts.Clear();
            if (ctx == null || ctx.Snapshot == null) return _scopedContracts;

            List<MsrActiveContract> local = MsrHypervisorEngine.GetContractsForSnapshot(ctx.Snapshot);
            for (int i = 0; i < local.Count; i++)
                _scopedContracts.Add(local[i]);

            for (int s = 0; s < ctx.LinkedSites.Count; s++)
            {
                MsrLinkedSiteSnapshot ls = ctx.LinkedSites[s];
                if (!ls.IsUp || ls.Snapshot == null) continue;
                List<MsrActiveContract> remote = MsrHypervisorEngine.GetContractsForSnapshot(ls.Snapshot);
                for (int i = 0; i < remote.Count; i++)
                {
                    MsrActiveContract rc = remote[i];
                    bool dup = false;
                    for (int k = 0; k < _scopedContracts.Count; k++)
                    {
                        if (_scopedContracts[k].ContractId == rc.ContractId) { dup = true; break; }
                    }
                    if (!dup) _scopedContracts.Add(rc);
                }
            }
            return _scopedContracts;
        }

        public string GetTabLabel(MsrConsoleContext ctx)
        {
            if (ctx.Snapshot == null) return "Contracts";
            List<MsrActiveContract> tabContracts = CollectScopedContracts(ctx);
            int pendingActionable = 0;
            for (int i = 0; i < tabContracts.Count; i++)
            {
                MsrActiveContract c = tabContracts[i];
                if (c.PendingOrder != null) pendingActionable++;
                if (c.RenewalState == MsrRenewalState.OfferPending && c.Phase != MsrContractPhase.Terminating)
                    pendingActionable++;
            }
            if (pendingActionable > 0) return $"Contracts (!{pendingActionable})";
            if (tabContracts.Count > 0) return $"Contracts ({tabContracts.Count})";
            return "Contracts";
        }

        public void OnComputerChanged(MsrConsoleContext ctx)
        {
            _creditCardBar.Reset();
            _activeView.Reset();
            _offersView.Reset();
            _feedback.Clear();
        }

        public void OnSnapshotRefreshed(MsrConsoleContext ctx) { }

        public void OnViewOnlyEnforced(MsrConsoleContext ctx)
        {
            _activeView.ClearConfirmations();
        }

        public bool TryHandleEscape(MsrConsoleContext ctx)
        {
            return _activeView.TryHandleEscape();
        }

        public void OnClose(MsrConsoleContext ctx)
        {
            _activeView.ClearConfirmations();
        }

        public void Draw(MsrConsoleContext ctx)
        {
            MsrNetworkSnapshot snap = ctx.Snapshot;
            if (snap == null) return;

            MsrHypervisorEngine.EnsureOffersPopulated();
            List<MsrActiveContract> netContracts = CollectScopedContracts(ctx);

            int totalVms = 0, runningVms = 0, pendingOrders = 0, pendingRenewals = 0, activeXfers = 0, slaIncomePerHour = 0, pausedSlaCount = 0;
            float payMult = MsrDifficultyProfile.EffectivePayoutMult;
            for (int i = 0; i < netContracts.Count; i++)
            {
                MsrActiveContract c = netContracts[i];
                totalVms += c.Vms.Count;
                runningVms += c.RunningVmCount;
                if (c.PendingOrder != null) pendingOrders++;
                if (c.RenewalState == MsrRenewalState.OfferPending && c.Phase != MsrContractPhase.Terminating)
                    pendingRenewals++;
                if (c.Phase == MsrContractPhase.Downloading || c.Phase == MsrContractPhase.Uploading ||
                    c.Phase == MsrContractPhase.Migrating || (c.Phase == MsrContractPhase.Terminating && !c.IsInOffboardNotice))
                    activeXfers++;
                if (c.Mode == MsrWorkloadMode.SlaContinuous &&
                    c.Phase != MsrContractPhase.Downloading && (c.Phase != MsrContractPhase.Terminating || c.IsInOffboardNotice))
                {
                    if (c.IsSlaPayoutSuspended)
                        pausedSlaCount++;
                    else
                        slaIncomePerHour += MsrMeteredBilling.GetDisplayLiveSlaRateInt(c, payMult, MsrGlobalMarketEngine.GetContractEffectiveRateMultiplier(c));
                }
            }

            int maxRank = 1;
            float maxYield = 1.0f;
            for (int r = 0; r < MsrHypervisorEngine.Reputations.Length; r++)
            {
                MsrPathReputation rep = MsrHypervisorEngine.Reputations[r];
                if (rep.Rank > maxRank) maxRank = rep.Rank;
                float y = MsrCalendarAndMarketMath.EvaluateReputationYieldMultiplier(rep.Xp);
                if (y > maxYield) maxYield = y;
            }
            float maxYieldPct = (maxYield - 1.0f) * 100f;

            long acctCr = MsrHypervisorEngine.AccountCredits;
            string crSub = acctCr < 0L
                ? "SLA DEBT — earnings pay debt first"
                : pausedSlaCount > 0
                    ? $"+{slaIncomePerHour:N0} Cr/hr ({pausedSlaCount} SLA paused)"
                    : slaIncomePerHour > 0 ? $"+{slaIncomePerHour:N0} Cr/hr active SLA" : "Accept contracts to earn Cr";

            int pendingActionable = pendingOrders + pendingRenewals;
            string pendingVal = pendingActionable > 0 ? $"{pendingActionable} Pending!" : "None";
            string pendingSub = pendingOrders > 0 && pendingRenewals > 0
                ? $"{pendingOrders} order · {pendingRenewals} renewal"
                : pendingRenewals > 0
                    ? $"{pendingRenewals} renewal quote{(pendingRenewals > 1 ? "s" : "")} in Active"
                    : pendingOrders > 0
                        ? "Approve or decline in Active"
                        : "All contracts steady";

            MsrCalendarDate curDate = MsrGlobalMarketEngine.GetCurrentDate();
            float compMult = MsrGlobalMarketEngine.CompositeMarketMultiplier;
            bool hasBoom = MsrGlobalMarketEngine.HasAnyBoomSector();
            Vector4 mktKpiCol = hasBoom ? MsrImGuiStyle.StatusOk
                              : compMult <= 0.95f ? MsrImGuiStyle.StatusWarn
                              : MsrImGuiStyle.UnitStorage;

            int clickedKpi = MsrImGuiWidgets.KpiStripInteractive(
                "ContractsKpi",
                new MsrKpiItem(acctCr < 0L ? "DATACENTER DEBT" : "DATACENTER CREDITS", $"{acctCr:N0} Cr",
                    crSub, acctCr < 0L ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.AccentOrange),
                new MsrKpiItem("ACTIVE CONTRACTS", $"{netContracts.Count} Active",
                    $"{runningVms} / {totalVms} VMs online", MsrImGuiStyle.UnitCompute),
                new MsrKpiItem("ORDERS & RENEWALS", pendingVal,
                    pendingSub, pendingActionable > 0 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusOk),
                new MsrKpiItem("TRANSFER PIPES", $"WAN {snap.TotalWanBandwidthGbps / 8f:F2} GB/s",
                    $"LAN {snap.TotalLanFabricGbps / 8f:F2} GB/s · {activeXfers} active xfer", MsrImGuiStyle.AccentCyan),
                new MsrKpiItem("MARKET & STANDING", $"{compMult:F2}x · {MsrCalendarAndMarketMath.FormatDateShort(in curDate)}",
                    $"Rank {maxRank}/4 (+{maxYieldPct:F0}% Yield) · {MsrGlobalMarketEngine.ActiveEvents.Count} Event(s)", mktKpiCol));

            if (clickedKpi == 1 || (clickedKpi == 2 && pendingActionable > 0))
                ctx.ContractsSubTab = MsrContractsSubTab.Active;
            else if (clickedKpi == 4)
                ctx.ContractsSubTab = MsrContractsSubTab.Reputation;

            ImGui.Spacing();

            _creditCardBar.Draw(ctx, ref _feedback);
            ImGui.Spacing();

            // Sub-tab switcher bar + inline timed feedback banner
            string actLbl = pendingActionable > 0
                ? $"Active Contracts ({netContracts.Count} · !{pendingActionable})"
                : $"Active Contracts ({netContracts.Count})";
            if (MsrImGuiWidgets.Button(actLbl, ctx.ContractsSubTab == MsrContractsSubTab.Active ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.TonePrimary))
                ctx.ContractsSubTab = MsrContractsSubTab.Active;
            ImGui.SameLine();
            if (MsrImGuiWidgets.Button($"Tender Board ({MsrHypervisorEngine.AvailableOffers.Count})", ctx.ContractsSubTab == MsrContractsSubTab.Offers ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.TonePrimary))
                ctx.ContractsSubTab = MsrContractsSubTab.Offers;
            ImGui.SameLine();
            int storyDone = MsrStoryArcService.GetTotalCompletedChapters();
            int storyTotal = MsrStoryArcService.GetTotalChapters();
            string mktBtnLbl = hasBoom
                ? $"Market & Factions (BOOM · {storyDone}/{storyTotal})"
                : $"Market & Factions ({storyDone}/{storyTotal})";
            if (MsrImGuiWidgets.Button(mktBtnLbl, ctx.ContractsSubTab == MsrContractsSubTab.Reputation ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.TonePrimary))
                ctx.ContractsSubTab = MsrContractsSubTab.Reputation;

            if (_feedback.IsActive)
            {
                ImGui.SameLine(0f, 14f);
                _feedback.Draw(ellipsis: true);
            }

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            if (ctx.ContractsSubTab == MsrContractsSubTab.Active)
            {
                _activeView.Draw(ctx, netContracts, ref _feedback);
            }
            else if (ctx.ContractsSubTab == MsrContractsSubTab.Offers)
            {
                _offersView.Draw(ctx, ref _feedback, onOfferAccepted: msg =>
                {
                    if (!string.IsNullOrEmpty(msg))
                        _feedback.Show(msg, 5.0f, MsrImGuiStyle.StatusOk);
                    _activeView.RequestSelectNewest();
                    ctx.ContractsSubTab = MsrContractsSubTab.Active;
                });
            }
            else
            {
                _marketRepView.Draw(
                    ctx,
                    netContracts,
                    ref _feedback,
                    onJumpToOffers: path =>
                    {
                        _offersView.SelectPathFilter(path);
                        ctx.ContractsSubTab = MsrContractsSubTab.Offers;
                    },
                    onJumpToFaction: faction =>
                    {
                        _offersView.SelectFactionFilter(faction);
                        ctx.ContractsSubTab = MsrContractsSubTab.Offers;
                    });
            }
        }
    }
}
