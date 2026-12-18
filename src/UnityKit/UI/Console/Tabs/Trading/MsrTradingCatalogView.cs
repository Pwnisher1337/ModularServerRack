using System;
using System.Collections.Generic;
using Assets.Scripts;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Trading Sub-Tab 1: Deterministic Faction Supply Catalog with clean single-unit pricing,
    /// live orbital transit &amp; unloading shuttle telemetry, and 1-click launch into the centered
    /// <see cref="MsrFreightOrderPopup"/> modal for quantity selection, Landing Pad diagnostics, and dispatch.
    /// </summary>
    internal sealed class MsrTradingCatalogView
    {
        private const float LeftRailWidth = 274f;
        private string _searchFilter = string.Empty;

        public void Reset()
        {
            _searchFilter = string.Empty;
        }

        public void Draw(MsrConsoleContext ctx, ref MsrTimedBanner feedback, Action<string> onOrderDispatched = null)
        {
            MsrNetworkSnapshot snap = ctx?.Snapshot;
            if (snap == null) return;

            MsrTradingRouteDef selectedRoute = MsrTradingCatalog.FindRoute(ctx.SelectedTradingRouteId)
                                            ?? MsrTradingCatalog.Routes[0];
            ctx.SelectedTradingRouteId = selectedRoute.RouteId;
            ctx.FreightOrderPopup.EnsureRouteCart(selectedRoute.RouteId);

            float availW = ImGui.GetContentRegionAvail().x;
            float availH = Mathf.Max(240f, ImGui.GetContentRegionAvail().y);
            float railW = Mathf.Clamp(LeftRailWidth, 215f, availW * 0.34f);

            // =================================================================
            // LEFT RAIL: FACTION SUPPLY ROUTES
            // =================================================================
            if (ImGui.BeginChild("##TradingRouteRail", new Vector2(railW, availH), false))
            {
                MsrImGuiWidgets.SectionHeader("SUPPLY ROUTES", $"{MsrTradingEngine.CommissionedCount}/{MsrTradingEngine.TotalRouteCount}");
                ImGui.Spacing();

                for (int i = 0; i < MsrTradingCatalog.Routes.Length; i++)
                {
                    MsrTradingRouteDef r = MsrTradingCatalog.Routes[i];
                    bool selected = string.Equals(r.RouteId, selectedRoute.RouteId, StringComparison.OrdinalIgnoreCase);
                    bool commissioned = MsrTradingEngine.IsRouteCommissioned(r.RouteId);
                    MsrActiveContract trial = commissioned ? null : MsrTradingEngine.FindActiveTrialContract(r.RouteId);
                    bool prereqOk = MsrTradingEngine.AreRoutePrereqsMet(r);

                    Vector4 stripeCol = commissioned ? MsrImGuiStyle.StatusOk
                                      : trial != null ? MsrImGuiStyle.AccentCyan
                                      : prereqOk ? MsrImGuiStyle.AccentOrange
                                      : MsrImGuiStyle.TextMuted;

                    string statusTxt = commissioned ? "READY"
                                     : trial != null ? FormatTrialProgressShort(trial)
                                     : prereqOk ? "LOCKED"
                                     : "PREREQ";

                    string subtitle = $"T{r.Tier} · {r.RouteTitle} · {MsrTradingCatalog.FormatPadSize(r.MinPadSize)}";
                    float? trialProg = trial != null
                        ? (float?)(trial.Phase == MsrContractPhase.Downloading || trial.Phase == MsrContractPhase.Uploading
                            ? trial.TransferFraction
                            : (trial.Mode == MsrWorkloadMode.BatchJob ? trial.BatchFraction : trial.TermFraction))
                        : null;

                    if (MsrImGuiWidgets.SelectableCard(
                            $"TrRoute_{r.RouteId}",
                            r.FactionName,
                            subtitle,
                            stripeCol,
                            selected,
                            rightTag: statusTxt,
                            rightTagColor: stripeCol,
                            borderColor: selected ? MsrImGuiStyle.AccentOrange : (Vector4?)null,
                            progressFrac: trialProg,
                            progressColor: MsrImGuiStyle.AccentCyan))
                    {
                        ctx.SelectedTradingRouteId = r.RouteId;
                        selectedRoute = r;
                        ctx.FreightOrderPopup.EnsureRouteCart(r.RouteId);
                    }
                    ImGui.Spacing();
                }
            }
            ImGui.EndChild();

            ImGui.SameLine(0f, 12f);

            // =================================================================
            // RIGHT WORKSPACE: ACTIVE SHUTTLES + ROUTE HEADER + CATALOG TABLE + SLIM FOOTER
            // =================================================================
            if (ImGui.BeginChild("##TradingCatalogMain", new Vector2(0f, availH), false, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
            {
                bool commissioned = MsrTradingEngine.IsRouteCommissioned(selectedRoute.RouteId);
                MsrActiveContract activeTrial = commissioned ? null : MsrTradingEngine.FindActiveTrialContract(selectedRoute.RouteId);

                // 1. Live Active Shuttles Banner (Transit countdown or Unloading progress)
                DrawActiveShuttlesSection(ctx, snap, ref feedback);

                // 2. Selected Route Header Card
                DrawRouteHeaderCard(ctx, selectedRoute, commissioned, activeTrial, ref feedback);
                ImGui.Spacing();

                // 3. Search Row
                MsrImGuiWidgets.SearchInput("##TradingItemSearch", ref _searchFilter, "Filter catalog items...", 240f);
                ImGui.SameLine(0f, 12f);
                List<MsrTradingCatalogItem> routeItems = MsrTradingCatalog.GetItemsForRoute(selectedRoute.RouteId);
                MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextMuted,
                    commissioned
                        ? $"{routeItems.Count} items · Priced per single unit (auto-packed into Vending stacks) · Click Order... to set quantity"
                        : $"{routeItems.Count} items previewed — pass Route Commissioning to unlock ordering");
                ImGui.Spacing();

                // 4. Dynamic Footer Reserve (measured from live ImGui FrameHeight + Spacing — zero clipping at any font scale!)
                float spY = ImGui.GetStyle().ItemSpacing.y;
                float footerReserve = MsrImGuiWidgets.FrameHeight + 28f + spY * 2f;
                float tableH = Mathf.Max(100f, ImGui.GetContentRegionAvail().y - footerReserve);

                DrawCatalogTable(ctx, selectedRoute, routeItems, commissioned, tableH, onOrderDispatched);

                // 5. Slim Single-Row Sticky Manifest & Dispatch Bar (ALWAYS visible without scrolling!)
                ImGui.Spacing();
                if (commissioned)
                    DrawSlimManifestFooter(ctx, snap, selectedRoute, onOrderDispatched);
                else
                    DrawLockedCatalogFooter(ctx, selectedRoute, activeTrial);
            }
            ImGui.EndChild();
        }

        private static void DrawActiveShuttlesSection(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            ref MsrTimedBanner feedback)
        {
            var deliveries = MsrTradingEngine.ActiveDeliveries;
            int shown = 0;
            MsrTimedBanner localFb = feedback;

            for (int i = 0; i < deliveries.Count; i++)
            {
                MsrFreightDelivery d = deliveries[i];
                if (d == null || !d.IsActive) continue;
                if (d.NetworkScopeId != 0L && snap.ScopeId != 0L && d.NetworkScopeId != snap.ScopeId) continue;
                shown++;

                Vector4 stripeCol = d.IsStalled ? MsrImGuiStyle.StatusErr
                                  : d.Phase == MsrFreightDeliveryPhase.InTransit ? MsrImGuiStyle.AccentOrange
                                  : MsrImGuiStyle.AccentCyan;

                MsrImGuiWidgets.FramedCard(
                    $"ActiveShuttle_{d.DeliveryId}",
                    MsrImGuiStyle.CardBg,
                    stripeCol,
                    stripeCol,
                    4f,
                    padR =>
                    {
                        string phaseBadge = FormatDeliveryPhaseBadge(d.Phase);
                        string recallLbl = $"Recall (85% Refund)##Recall_{d.DeliveryId}";
                        bool canRecall = !d.RecallRequested &&
                                         d.Phase != MsrFreightDeliveryPhase.ClosingDoors &&
                                         d.Phase != MsrFreightDeliveryPhase.Departing;
                        float rightW = MsrImGuiWidgets.MeasureBadgeWidth(phaseBadge)
                                     + (canRecall ? MsrImGuiWidgets.MeasureButtonWidth(recallLbl) + 8f : 0f)
                                     + padR + 6f;

                        MsrImGuiWidgets.Badge("SHUTTLE", stripeCol);
                        ImGui.SameLine(0f, 6f);
                        float leftBudget = Mathf.Max(120f, ImGui.GetContentRegionAvail().x - rightW);
                        string countInfo = d.Phase == MsrFreightDeliveryPhase.InTransit
                            ? $"{d.TotalUnits:N0} units inbound"
                            : $"{d.DeliveredUnits:N0}/{d.TotalUnits:N0} delivered";
                        MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary,
                            $"{d.FactionName} ({d.ShuttleType}) -> {d.PadName}   ·   {countInfo}",
                            leftBudget);

                        ImGui.SameLine();
                        MsrImGuiWidgets.AlignRight(rightW, minGap: 8f);
                        MsrImGuiWidgets.Badge(phaseBadge, stripeCol);
                        if (canRecall)
                        {
                            ImGui.SameLine(0f, 6f);
                            if (ctx.ControlButton(recallLbl, MsrImGuiStyle.ToneDanger))
                            {
                                if (ctx.Motherboard != null && !MsrUiRuntime.IsPreviewMode)
                                    ctx.Motherboard.SendRecallFreightShuttle(d.DeliveryId);
                                else
                                    MsrTradingEngine.RecallDelivery(d.DeliveryId, out _);
                                localFb.Show($"Recalling {d.FactionName} shuttle from '{d.PadName}' (85% refund on remaining cargo)...", 4.5f, MsrImGuiStyle.StatusWarn);
                                ctx.RequestRefresh();
                            }
                        }

                        float barFrac = d.Phase == MsrFreightDeliveryPhase.InTransit ? d.TransitFraction : d.ProgressFraction;
                        string barOverlay = string.IsNullOrEmpty(d.StatusNote)
                            ? $"{d.DeliveredUnits:N0}/{d.TotalUnits:N0}"
                            : d.StatusNote;
                        MsrImGuiWidgets.UsageBar(barFrac, barOverlay, stripeCol, height: 18f);
                    });
                ImGui.Spacing();
            }

            feedback = localFb;
        }

        private static void DrawRouteHeaderCard(
            MsrConsoleContext ctx,
            MsrTradingRouteDef route,
            bool commissioned,
            MsrActiveContract activeTrial,
            ref MsrTimedBanner feedback)
        {
            MsrTimedBanner localFb = feedback;
            Vector4 stripe = commissioned ? MsrImGuiStyle.StatusOk
                           : activeTrial != null ? MsrImGuiStyle.AccentCyan
                           : MsrImGuiStyle.GetTierVec(route.Tier);

            MsrImGuiWidgets.FramedCard(
                $"RouteHdr_{route.RouteId}",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.Border,
                stripe,
                4f,
                padR =>
                {
                    MsrImGuiWidgets.Badge($"T{route.Tier}", MsrImGuiStyle.GetTierVec(route.Tier));
                    ImGui.SameLine(0f, 6f);
                    MsrImGuiWidgets.Badge(route.FactionTag, stripe);
                    ImGui.SameLine(0f, 8f);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, $"{route.FactionName}  —  {route.RouteTitle}");

                    string stBadge = commissioned ? "COMMISSIONED"
                                   : activeTrial != null ? "TRIAL ACTIVE"
                                   : "LOCKED";
                    bool isCreative = !MsrUiRuntime.IsPreviewMode && WorldManager.IsCreative();
                    string crLbl = commissioned ? "[Creative] Revoke##CrRev" : "[Creative] Unlock##CrUnl";
                    float rightW = MsrImGuiWidgets.MeasureBadgeWidth(stBadge) + padR + 4f;
                    if (isCreative) rightW += MsrImGuiWidgets.MeasureButtonWidth(crLbl) + 8f;

                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(rightW, minGap: 8f);
                    MsrImGuiWidgets.Badge(stBadge, stripe);
                    if (isCreative)
                    {
                        ImGui.SameLine(0f, 6f);
                        if (ctx.ControlButton(crLbl, MsrImGuiStyle.ToneDark))
                        {
                            ctx.Motherboard?.SendCreativeSetRouteCommissioned(route.RouteId, !commissioned);
                            localFb.Show(commissioned ? $"Revoked '{route.RouteTitle}'." : $"Commissioned '{route.RouteTitle}' (Creative).", 3.5f, MsrImGuiStyle.AccentCyan);
                            ctx.RequestRefresh();
                        }
                    }

                    ImGui.Spacing();
                    MsrImGuiWidgets.Badge(MsrTradingCatalog.FormatPadSize(route.MinPadSize), MsrImGuiStyle.AccentCyan);
                    ImGui.SameLine(0f, 5f);
                    if (route.IsGasTankerRoute)
                    {
                        MsrImGuiWidgets.Badge("GAS TANKER · PAD PIPE", MsrImGuiStyle.UnitStorage);
                        ImGui.SameLine(0f, 5f);
                    }
                    else if (route.RequiresRefrigeratedVending)
                    {
                        MsrImGuiWidgets.Badge("REFRIGERATED VENDING", MsrImGuiStyle.AccentCyan);
                        ImGui.SameLine(0f, 5f);
                    }
                    else
                    {
                        MsrImGuiWidgets.Badge("VENDING MACHINE", MsrImGuiStyle.TextSecondary);
                        ImGui.SameLine(0f, 5f);
                    }
                    if (route.RequiresBreathableHangar)
                    {
                        MsrImGuiWidgets.Badge("BREATHABLE HANGAR", MsrImGuiStyle.StatusOk);
                        ImGui.SameLine(0f, 5f);
                    }
                    if (route.RequiresL2SecurityForDispatch)
                    {
                        MsrImGuiWidgets.Badge("HARDENED L2 SITE", MsrImGuiStyle.StatusWarn);
                        ImGui.SameLine(0f, 5f);
                    }
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, route.UnlockSummary, Mathf.Max(140f, ImGui.GetContentRegionAvail().x - padR));
                });

            feedback = localFb;
        }

        private void DrawCatalogTable(
            MsrConsoleContext ctx,
            MsrTradingRouteDef route,
            List<MsrTradingCatalogItem> items,
            bool commissioned,
            float height,
            Action<string> onOrderDispatched)
        {
            ImGuiTableFlags flags = ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.BordersInnerH |
                                    ImGuiTableFlags.ScrollY |
                                    ImGuiTableFlags.SizingStretchProp;

            if (!ImGui.BeginTable("##TradingCatalogTbl", 5, flags, new Vector2(0f, Mathf.Max(90f, height))))
                return;

            ImGui.TableSetupScrollFreeze(0, 1);
            ImGui.TableSetupColumn("Item / Commodity", ImGuiTableColumnFlags.WidthStretch, 2.2f);
            ImGui.TableSetupColumn("Category", ImGuiTableColumnFlags.WidthFixed, 108f);
            ImGui.TableSetupColumn("Packing & Notes", ImGuiTableColumnFlags.WidthStretch, 2.1f);
            ImGui.TableSetupColumn(route.IsGasTankerRoute ? "Price / 100m" : "Price / Unit", ImGuiTableColumnFlags.WidthFixed, 98f);
            ImGui.TableSetupColumn("Order", ImGuiTableColumnFlags.WidthFixed, 128f);
            ImGui.TableHeadersRow();

            string filter = (_searchFilter ?? string.Empty).Trim();

            for (int i = 0; i < items.Count; i++)
            {
                MsrTradingCatalogItem it = items[i];
                if (filter.Length > 0 &&
                    it.DisplayName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0 &&
                    it.Category.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0 &&
                    it.Note.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                int cartQty = ctx.FreightOrderPopup.GetItemQuantity(route.RouteId, it.ItemId);

                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                MsrImGuiWidgets.TextEllipsis(cartQty > 0 ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.TextPrimary, it.DisplayName);

                ImGui.TableNextColumn();
                Vector4 catCol = it.RequiresRefrigerated ? MsrImGuiStyle.AccentCyan
                               : it.CargoKind == MsrFreightCargoKind.BulkGas ? MsrImGuiStyle.UnitStorage
                               : it.Genes != null ? MsrImGuiStyle.StatusOk
                               : MsrImGuiStyle.TextSecondary;
                MsrImGuiWidgets.TextEllipsis(catCol, it.Category);

                ImGui.TableNextColumn();
                MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextMuted, it.Note);

                ImGui.TableNextColumn();
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.AccentOrange, $"{MsrTradingCatalog.GetEffectiveUnitPrice(it):N0} Cr");

                ImGui.TableNextColumn();
                if (!commissioned)
                {
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "Locked");
                }
                else
                {
                    string btnLbl = cartQty > 0
                        ? $"Edit ({cartQty:N0})...##ord_{it.ItemId}"
                        : $"Order...##ord_{it.ItemId}";
                    MsrButtonTone tone = cartQty > 0 ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.TonePrimary;
                    if (MsrImGuiWidgets.Button(btnLbl, tone, minWidth: 108f))
                        ctx.FreightOrderPopup.OpenForItem(route.RouteId, it.ItemId, onOrderDispatched);
                }
            }

            ImGui.EndTable();
        }

        private static void DrawSlimManifestFooter(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrTradingRouteDef route,
            Action<string> onOrderDispatched)
        {
            ctx.FreightOrderPopup.GetCartSummary(route.RouteId, out int lines, out int totalUnits, out int totalStacks, out int totalCostCr);
            bool hasCart = totalUnits > 0;
            Vector4 stripe = hasCart ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.Border;

            MsrImGuiWidgets.FramedCard(
                "TradingSlimFooter",
                MsrImGuiStyle.CardBg,
                hasCart ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.Border,
                stripe,
                4f,
                padR =>
                {
                    string clrLbl = "Clear##TrSlimClr";
                    string openLbl = hasCart
                        ? $"Review & Dispatch ({totalCostCr:N0} Cr)...##TrOpenOrderPop"
                        : "Open Order & Pad Setup...##TrOpenOrderPop";
                    float rightW = (hasCart ? MsrImGuiWidgets.MeasureButtonWidth(clrLbl) + 6f : 0f)
                                 + MsrImGuiWidgets.MeasureButtonWidth(openLbl)
                                 + padR + 8f;

                    string padChip = snap.LandingPads.Count > 0 ? $"{snap.LandingPads.Count} PAD{(snap.LandingPads.Count == 1 ? "" : "S")} WIRED" : "NO PAD WIRED";
                    Vector4 padCol = snap.LandingPads.Count > 0 ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusWarn;
                    MsrImGuiWidgets.Badge(padChip, padCol);
                    ImGui.SameLine(0f, 8f);

                    float leftBudget = Mathf.Max(120f, ImGui.GetContentRegionAvail().x - rightW);
                    string unitWord = route.IsGasTankerRoute
                        ? (totalStacks == 1 ? "lot" : "lots")
                        : (totalStacks == 1 ? "stack" : "stacks");
                    string summary = hasCart
                        ? $"Staged Manifest: {lines} item type(s) · {totalUnits:N0} units ({totalStacks} {unitWord}) · {totalCostCr:N0} Cr"
                        : $"Click 'Order...' on any {route.FactionName} item to select quantity, inspect pads & dispatch.";
                    MsrImGuiWidgets.TextEllipsis(hasCart ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.TextSecondary, summary, leftBudget);

                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(rightW, minGap: 8f);
                    if (hasCart)
                    {
                        if (MsrImGuiWidgets.Button(clrLbl, MsrImGuiStyle.ToneDark))
                            ctx.FreightOrderPopup.ClearCart();
                        ImGui.SameLine(0f, 6f);
                    }
                    if (MsrImGuiWidgets.Button(openLbl, hasCart ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.TonePrimary))
                        ctx.FreightOrderPopup.OpenForManifest(route.RouteId, onOrderDispatched);
                });
        }

        private static void DrawLockedCatalogFooter(
            MsrConsoleContext ctx,
            MsrTradingRouteDef route,
            MsrActiveContract activeTrial)
        {
            MsrImGuiWidgets.FramedCard(
                "TradingLockedFooter",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.Border,
                activeTrial != null ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.AccentOrange,
                4f,
                padR =>
                {
                    string btnLbl = activeTrial != null
                        ? "View Active Trial ->##TrViewTrial"
                        : "Open Route Commissioning ->##TrGoComm";
                    float btnW = MsrImGuiWidgets.MeasureButtonWidth(btnLbl) + padR + 6f;
                    float leftW = Mathf.Max(160f, ImGui.GetContentRegionAvail().x - btnW);

                    string msg = activeTrial != null
                        ? $"Qualification Trial running on Cluster '{activeTrial.GroupName}' ({FormatTrialProgressShort(activeTrial)}) — Trade Clearance unlocks automatically on completion."
                        : $"Pass '{route.FactionName}' Qualification Trial on your servers to permanently unlock this catalog (no Landing Pad needed!).";
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, msg, leftW);

                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(btnW, minGap: 8f);
                    if (MsrImGuiWidgets.Button(btnLbl, MsrImGuiStyle.ToneOrange))
                        ctx.TradingSubTab = MsrTradingSubTab.RouteCommissioning;
                });
        }

        private static string FormatTrialProgressShort(MsrActiveContract c)
        {
            if (c == null) return "ACTIVE";
            if (c.Phase == MsrContractPhase.Downloading)
                return $"DL {c.TransferFraction * 100f:F0}%";
            if (c.Phase == MsrContractPhase.Uploading)
                return $"UP {c.TransferFraction * 100f:F0}%";
            if (c.Mode == MsrWorkloadMode.BatchJob)
                return $"TRIAL {c.BatchFraction * 100f:F0}%";
            return $"TRIAL {c.TermFraction * 100f:F0}%";
        }

        private static string FormatDeliveryPhaseBadge(MsrFreightDeliveryPhase phase)
        {
            switch (phase)
            {
                case MsrFreightDeliveryPhase.InTransit:         return "IN TRANSIT";
                case MsrFreightDeliveryPhase.Approaching:       return "APPROACHING";
                case MsrFreightDeliveryPhase.Landing:           return "LANDING";
                case MsrFreightDeliveryPhase.OpeningDoors:      return "DOCKING";
                case MsrFreightDeliveryPhase.Unloading:         return "UNLOADING";
                case MsrFreightDeliveryPhase.PausedVendingFull: return "VENDING FULL";
                case MsrFreightDeliveryPhase.PausedAtmosphere:  return "ATMOS LOST";
                case MsrFreightDeliveryPhase.PausedPipeFull:    return "PIPE FULL";
                case MsrFreightDeliveryPhase.ClosingDoors:      return "SEALING";
                case MsrFreightDeliveryPhase.Departing:         return "DEPARTING";
                default:                                        return "COMPLETE";
            }
        }
    }
}
