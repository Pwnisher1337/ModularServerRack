using System;
using System.Collections.Generic;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Tab 6: Orbital Freight &amp; Trade Clearances hub combining:
    ///   1. Supply Catalog — Deterministic Faction catalogs, manifest cart, wired Landing Pad readiness
    ///      diagnostics, automated 3D cargo shuttle dispatch, and live stack-by-stack / gas tanker unloading.
    ///   2. Route Commissioning — Lore-driven Qualification Trials run directly on your servers (no Landing Pad
    ///      required upfront!) to permanently commission each Stationeers Faction's orbital supply route.
    /// </summary>
    internal sealed class MsrTradingTab : IMsrConsoleTab
    {
        private readonly MsrTradingCatalogView _catalogView = new MsrTradingCatalogView();
        private readonly MsrTradingCommissioningView _commissioningView = new MsrTradingCommissioningView();
        private MsrTimedBanner _feedback;

        public MsrConsoleTabId Id => MsrConsoleTabId.Trading;
        public bool IsVisible(MsrConsoleContext ctx) => true;

        public string GetTabLabel(MsrConsoleContext ctx)
        {
            long scopeId = ctx?.Snapshot != null ? ctx.Snapshot.ScopeId : 0L;
            if (MsrTradingEngine.HasStalledDelivery(scopeId))
                return "Trading (!STALL)";
            if (MsrTradingEngine.HasShuttleAwaitingClearance(scopeId))
                return "Trading (!CLEAR)";

            int activeCount = CountActiveDeliveries(scopeId);
            if (activeCount > 0)
                return $"Trading ({activeCount})";

            return "Trading";
        }

        public void OnComputerChanged(MsrConsoleContext ctx)
        {
            _catalogView.Reset();
            _commissioningView.Reset();
            ctx?.FreightOrderPopup?.Reset();
            _feedback.Clear();
        }

        public void OnSnapshotRefreshed(MsrConsoleContext ctx) { }
        public void OnViewOnlyEnforced(MsrConsoleContext ctx) { }
        public bool TryHandleEscape(MsrConsoleContext ctx) => false;
        public void OnClose(MsrConsoleContext ctx) { }

        public void Draw(MsrConsoleContext ctx)
        {
            MsrNetworkSnapshot snap = ctx?.Snapshot;
            if (snap == null) return;

            long acctCr = MsrHypervisorEngine.AccountCredits;
            int commissioned = MsrTradingEngine.CommissionedCount;
            int totalRoutes = MsrTradingEngine.TotalRouteCount;
            int activeTrials = CountActiveClearanceTrials();
            int activeShuttles = CountActiveDeliveries(snap.ScopeId);
            bool anyStalled = MsrTradingEngine.HasStalledDelivery(snap.ScopeId);
            bool anyClearance = MsrTradingEngine.HasShuttleAwaitingClearance(snap.ScopeId);

            // Summarize wired Landing Pads & Vending Machines on this Data Cable Network
            int padCount = snap.LandingPads.Count;
            int readyPads = 0;
            int breathablePads = 0;
            MsrPadSizeTier bestPadSize = MsrPadSizeTier.None;
            int stdFree = 0, stdTotal = 0, refrigFree = 0, refrigTotal = 0, refrigCount = 0;
            for (int i = 0; i < padCount; i++)
            {
                MsrLandingPadSnapshot p = snap.LandingPads[i];
                if (p == null) continue;
                if (p.IsOperational) readyPads++;
                if (p.IsBreathableHangar) breathablePads++;
                if (p.MaxPadSize > bestPadSize) bestPadSize = p.MaxPadSize;
                stdFree += p.StandardFreeSlots;
                stdTotal += p.StandardTotalSlots;
                refrigFree += p.RefrigeratedFreeSlots;
                refrigTotal += p.RefrigeratedTotalSlots;
                refrigCount += p.RefrigeratedVendingCount;
            }

            string padVal = padCount > 0 ? $"{readyPads}/{padCount} Online" : "0 Wired";
            string padSub = padCount > 0
                ? $"Max {MsrTradingCatalog.FormatPadSize(bestPadSize)} · {breathablePads} Breathable"
                : "Trials run without a pad!";
            Vector4 padCol = readyPads > 0 ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.TextMuted;

            int allFree = stdFree + refrigFree;
            int allTotal = stdTotal + refrigTotal;
            string vendVal = allTotal > 0 ? $"{allFree}/{allTotal} Free" : "No Vending";
            string vendSub = refrigCount > 0
                ? $"{refrigFree}/{refrigTotal} Refrigerated ({refrigCount} unit)"
                : (allTotal > 0 ? "Standard Vending only" : "Wire Vending to pad net");
            Vector4 vendCol = allTotal <= 0 ? MsrImGuiStyle.TextMuted
                            : (allFree <= 0 ? MsrImGuiStyle.StatusErr : (allFree < 10 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.AccentCyan));

            string routeSub = activeTrials > 0
                ? $"{activeTrials} Qualification Trial(s) live"
                : (commissioned < totalRoutes ? "Run Trials to unlock routes" : "All orbital routes commissioned!");
            Vector4 routeCol = commissioned >= totalRoutes ? MsrImGuiStyle.StatusOk
                             : (activeTrials > 0 ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.AccentOrange);

            string shuttleVal = anyStalled ? "STALLED!"
                              : anyClearance ? "AWAIT CLEAR"
                              : (activeShuttles > 0 ? $"{activeShuttles} Active" : "Pad Idle");
            string shuttleSub = anyStalled
                ? "Check Vending / Hangar / Pipe!"
                : anyClearance
                    ? "Clear landing or liftoff"
                    : (activeShuttles > 0 ? "Orbital freight in progress" : (snap.TotalWanBandwidthGbps > 0.01f ? $"WAN {snap.TotalWanBandwidthGbps:F0} Gbps ready" : "Requires online WAN Uplink"));
            Vector4 shuttleCol = anyStalled ? MsrImGuiStyle.StatusErr
                               : anyClearance ? MsrImGuiStyle.AccentOrange
                               : (activeShuttles > 0 ? MsrImGuiStyle.AccentCyan : (snap.TotalWanBandwidthGbps > 0.01f ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusWarn));

            int clickedKpi = MsrImGuiWidgets.KpiStripInteractive(
                "TradingKpi",
                new MsrKpiItem(acctCr < 0L ? "SLA DEBT" : "TREASURY CREDITS", $"{acctCr:N0} Cr",
                    acctCr < 0L ? "Click to settle debt via Card" : "Click to deposit / withdraw",
                    acctCr < 0L ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.AccentOrange),
                new MsrKpiItem("COMMISSIONED ROUTES", $"{commissioned} / {totalRoutes}",
                    routeSub, routeCol),
                new MsrKpiItem("WIRED LANDING PADS", padVal,
                    padSub, padCol),
                new MsrKpiItem("VENDING RECEIVERS", vendVal,
                    vendSub, vendCol),
                new MsrKpiItem("ORBITAL SHUTTLES", shuttleVal,
                    shuttleSub, shuttleCol));

            if (clickedKpi == 0)
                ctx.SwitchTab(MsrConsoleTabId.Contracts);
            else if (clickedKpi == 1)
                ctx.TradingSubTab = MsrTradingSubTab.RouteCommissioning;
            else if (clickedKpi == 2 || clickedKpi == 3 || clickedKpi == 4)
                ctx.TradingSubTab = MsrTradingSubTab.SupplyCatalog;

            ImGui.Spacing();

            // Sub-tab switcher bar + inline timed feedback banner
            MsrNav.SubTabsBegin("##TrSubTabs");
            if (MsrNav.SubTab("Supply Catalog & Dispatch##TrSub0", ctx.TradingSubTab == MsrTradingSubTab.SupplyCatalog))
                ctx.TradingSubTab = MsrTradingSubTab.SupplyCatalog;

            ImGui.SameLine();
            string commLbl = activeTrials > 0
                ? $"Route Commissioning ({commissioned}/{totalRoutes} · {activeTrials} Trial)##TrSub1"
                : $"Route Commissioning ({commissioned}/{totalRoutes})##TrSub1";
            if (MsrNav.SubTab(commLbl, ctx.TradingSubTab == MsrTradingSubTab.RouteCommissioning))
                ctx.TradingSubTab = MsrTradingSubTab.RouteCommissioning;
            MsrNav.SubTabsEnd();

            if (_feedback.IsActive)
            {
                ImGui.SameLine(0f, 14f);
                _feedback.Draw(ellipsis: true);
            }

            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(MsrKit.HelpButtonWidth + 4f, minGap: 8f);
            MsrKit.HelpButton(ctx, MsrGuideTopicId.TradingOrbitalFreight, "TradingTab");

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            if (ctx.TradingSubTab == MsrTradingSubTab.SupplyCatalog)
                _catalogView.Draw(ctx, ref _feedback, onOrderDispatched: msg =>
                {
                    if (!string.IsNullOrEmpty(msg))
                        _feedback.Show(msg, 5.5f, MsrImGuiStyle.StatusOk);
                });
            else
                _commissioningView.Draw(ctx, ref _feedback, onTrialDeployed: msg =>
                {
                    if (!string.IsNullOrEmpty(msg))
                        _feedback.Show(msg, 5.0f, MsrImGuiStyle.StatusOk);
                });
        }

        private static int CountActiveDeliveries(long scopeId)
        {
            int count = 0;
            var list = MsrTradingEngine.ActiveDeliveries;
            for (int i = 0; i < list.Count; i++)
            {
                MsrFreightDelivery d = list[i];
                if (d != null && d.IsActive && (scopeId == 0L || d.NetworkScopeId == 0L || d.NetworkScopeId == scopeId))
                    count++;
            }
            return count;
        }

        private static int CountActiveClearanceTrials()
        {
            int count = 0;
            var contracts = MsrHypervisorEngine.ActiveContracts;
            for (int i = 0; i < contracts.Count; i++)
            {
                if (contracts[i] != null && contracts[i].IsClearanceTrial)
                    count++;
            }
            return count;
        }
    }
}
