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
    /// and Sector Reputation sub-views.
    /// </summary>
    internal sealed class MsrContractsTab : IMsrConsoleTab
    {
        private readonly MsrCreditCardBarView _creditCardBar = new MsrCreditCardBarView();
        private readonly MsrActiveContractsView _activeView = new MsrActiveContractsView();
        private readonly MsrContractOffersView _offersView = new MsrContractOffersView();
        private readonly MsrContractReputationView _reputationView = new MsrContractReputationView();
        private MsrTimedBanner _feedback;

        public MsrConsoleTabId Id => MsrConsoleTabId.Contracts;

        public string GetTabLabel(MsrConsoleContext ctx)
        {
            if (ctx.Snapshot == null) return "Contracts";
            List<MsrActiveContract> tabContracts = MsrHypervisorEngine.GetContractsForSnapshot(ctx.Snapshot);
            int pendingOrders = 0;
            for (int i = 0; i < tabContracts.Count; i++)
            {
                if (tabContracts[i].PendingOrder != null) pendingOrders++;
            }
            if (pendingOrders > 0) return $"Contracts (!{pendingOrders})";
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
            List<MsrActiveContract> netContracts = MsrHypervisorEngine.GetContractsForSnapshot(snap);

            int totalVms = 0, runningVms = 0, pendingOrders = 0, activeXfers = 0, slaIncomePerHour = 0, pausedSlaCount = 0;
            float payMult = MsrConfig.ContractPayoutMultiplier;
            float marketMult = MsrHypervisorEngine.MarketRateMultiplier;
            for (int i = 0; i < netContracts.Count; i++)
            {
                MsrActiveContract c = netContracts[i];
                totalVms += c.Vms.Count;
                runningVms += c.RunningVmCount;
                if (c.PendingOrder != null) pendingOrders++;
                if (c.Phase == MsrContractPhase.Downloading || c.Phase == MsrContractPhase.Uploading ||
                    c.Phase == MsrContractPhase.Migrating || (c.Phase == MsrContractPhase.Terminating && !c.IsInOffboardNotice))
                    activeXfers++;
                if (c.Mode == MsrWorkloadMode.SlaContinuous &&
                    c.Phase != MsrContractPhase.Downloading && (c.Phase != MsrContractPhase.Terminating || c.IsInOffboardNotice))
                {
                    if (c.IsSlaPayoutSuspended)
                        pausedSlaCount++;
                    else
                        slaIncomePerHour += MsrMeteredBilling.GetDisplayLiveSlaRateInt(c, payMult, marketMult);
                }
            }

            long acctCr = MsrHypervisorEngine.AccountCredits;
            string crSub = acctCr < 0L
                ? "SLA DEBT — earnings pay debt first"
                : pausedSlaCount > 0
                    ? $"+{slaIncomePerHour:N0} Cr/hr ({pausedSlaCount} SLA paused)"
                    : slaIncomePerHour > 0 ? $"+{slaIncomePerHour:N0} Cr/hr active SLA" : "Accept contracts to earn Cr";

            MsrImGuiWidgets.KpiStrip(
                new MsrKpiItem(acctCr < 0L ? "DATACENTER DEBT" : "DATACENTER CREDITS", $"{acctCr:N0} Cr",
                    crSub, acctCr < 0L ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.AccentOrange),
                new MsrKpiItem("ACTIVE CONTRACTS", $"{netContracts.Count} Active",
                    $"{runningVms} / {totalVms} VMs online", MsrImGuiStyle.UnitCompute),
                new MsrKpiItem("CHANGE ORDERS", pendingOrders > 0 ? $"{pendingOrders} Pending!" : "None",
                    pendingOrders > 0 ? "Approve or decline in Active" : "All contracts steady",
                    pendingOrders > 0 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusOk),
                new MsrKpiItem("TRANSFER PIPES", $"WAN {snap.TotalWanBandwidthGbps / 8f:F2} GB/s",
                    $"LAN {snap.TotalLanFabricGbps / 8f:F2} GB/s · {activeXfers} active xfer", MsrImGuiStyle.AccentCyan),
                new MsrKpiItem("SECTOR REPUTATION", $"Rank {MsrHypervisorEngine.GetHighestRank()} / 4",
                    $"{MsrHypervisorEngine.AvailableOffers.Count} open offers", MsrImGuiStyle.UnitStorage));

            ImGui.Spacing();

            _creditCardBar.Draw(ctx, ref _feedback);
            ImGui.Spacing();

            // Sub-tab switcher bar + inline timed feedback banner
            string actLbl = pendingOrders > 0
                ? $"Active Contracts ({netContracts.Count} · !{pendingOrders})"
                : $"Active Contracts ({netContracts.Count})";
            if (MsrImGuiWidgets.Button(actLbl, ctx.ContractsSubTab == MsrContractsSubTab.Active ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.TonePrimary))
                ctx.ContractsSubTab = MsrContractsSubTab.Active;
            ImGui.SameLine();
            if (MsrImGuiWidgets.Button($"Available Offers ({MsrHypervisorEngine.AvailableOffers.Count})", ctx.ContractsSubTab == MsrContractsSubTab.Offers ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.TonePrimary))
                ctx.ContractsSubTab = MsrContractsSubTab.Offers;
            ImGui.SameLine();
            if (MsrImGuiWidgets.Button("Reputation & History", ctx.ContractsSubTab == MsrContractsSubTab.Reputation ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.TonePrimary))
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
                _offersView.Draw(ctx, ref _feedback, onOfferAccepted: () =>
                {
                    _activeView.RequestSelectNewest();
                    ctx.ContractsSubTab = MsrContractsSubTab.Active;
                });
            }
            else
            {
                _reputationView.Draw();
            }
        }
    }
}
