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
        private const float MinLeftRailWidth = 274f;
        private string _searchFilter = string.Empty;
        private readonly MsrTableColumn[] _catCols = new MsrTableColumn[5];

        public void Reset()
        {
            _searchFilter = string.Empty;
        }

        private static float MeasureRouteRailWidth(float availW)
        {
            float tagW = Mathf.Max(
                ImGui.CalcTextSize("TRIAL 100%").x,
                Mathf.Max(ImGui.CalcTextSize("LOCKED").x, ImGui.CalcTextSize("PREREQ").x));
            float needed = MinLeftRailWidth;
            for (int i = 0; i < MsrTradingCatalog.Routes.Length; i++)
            {
                MsrTradingRouteDef r = MsrTradingCatalog.Routes[i];
                float titleRowW = ImGui.CalcTextSize(r.FactionName).x + tagW + 68f;
                float subRowW = ImGui.CalcTextSize($"T{r.Tier} · {r.RouteTitle}").x + 54f;
                float cardNeed = Mathf.Max(titleRowW, subRowW);
                if (cardNeed > needed) needed = cardNeed;
            }
            float maxRail = Mathf.Max(MinLeftRailWidth, availW * 0.34f);
            return Mathf.Clamp(Mathf.Ceil(needed), 215f, maxRail);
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
            float railW = MeasureRouteRailWidth(availW);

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

                    string subtitle = $"T{r.Tier} · {r.RouteTitle}";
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
                    if (ImGui.IsItemHovered())
                    {
                        MsrImGuiWidgets.SetHoverHint(
                            $"{r.FactionName} — {r.RouteTitle} ({MsrTradingCatalog.FormatPadSize(r.MinPadSize)}): {r.UnlockSummary}",
                            commissioned || trial != null ? MsrHintTone.Metric : MsrHintTone.Info,
                            $"T{r.Tier}");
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

                // 3. Search Row (dynamically sized to font metrics so placeholder never clips)
                float searchW = Mathf.Clamp(
                    Mathf.Ceil(ImGui.CalcTextSize("Filter catalog items...").x + 56f),
                    240f,
                    Mathf.Max(260f, ImGui.GetContentRegionAvail().x * 0.36f));
                MsrImGuiWidgets.SearchInput("##TradingItemSearch", ref _searchFilter, "Filter catalog items...", searchW);
                ImGui.SameLine(0f, 12f);
                List<MsrTradingCatalogItem> routeItems = MsrTradingCatalog.GetItemsForRoute(selectedRoute.RouteId);
                MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextMuted,
                    commissioned
                        ? $"{routeItems.Count} items · Priced per unit (auto-packed into stacks) · Click Order..."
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

                bool awaitingClear = d.IsAwaitingClearance;
                Vector4 stripeCol = d.IsStalled ? MsrImGuiStyle.StatusErr
                                  : awaitingClear ? MsrImGuiStyle.AccentOrange
                                  : MsrImGuiStyle.AccentCyan;

                MsrImGuiWidgets.FramedCard(
                    $"ActiveShuttle_{d.DeliveryId}",
                    MsrImGuiStyle.CardBg,
                    stripeCol,
                    stripeCol,
                    4f,
                    padR =>
                    {
                        string phaseBadge = d.HoldingAtTaxiTile
                            ? "TAXI HOLD"
                            : FormatDeliveryPhaseBadge(d.Phase, d.HoldForClearance);
                        MsrTone badgeTone = d.IsStalled ? MsrTone.Danger
                                          : d.Phase == MsrFreightDeliveryPhase.AwaitingDeparture ? MsrTone.Ok
                                          : awaitingClear ? MsrTone.Brand
                                          : MsrTone.Info;

                        string clearBtnText = d.HoldingAtTaxiTile ? "Clear Taxi Hold"
                                            : d.Phase == MsrFreightDeliveryPhase.HoldingOrbit ? "Clear to Land"
                                            : d.Phase == MsrFreightDeliveryPhase.AwaitingDeparture ? "Clear for Liftoff"
                                            : null;
                        bool canClear = !ctx.ViewOnly && clearBtnText != null && !d.RecallRequested;

                        bool canToggleHold = !ctx.ViewOnly && !d.RecallRequested &&
                                             d.Phase != MsrFreightDeliveryPhase.ClosingDoors &&
                                             d.Phase != MsrFreightDeliveryPhase.Departing &&
                                             !awaitingClear;
                        string holdToggleTxt = d.HoldForClearance ? "Hangar Hold: ON" : "Hangar Hold: OFF";

                        bool canRecall = !ctx.ViewOnly && !d.RecallRequested &&
                                         d.Phase != MsrFreightDeliveryPhase.AwaitingDeparture &&
                                         d.Phase != MsrFreightDeliveryPhase.ClosingDoors &&
                                         d.Phase != MsrFreightDeliveryPhase.Departing;

                        float rightW = padR + 6f;
                        if (canClear) rightW += MsrImGuiWidgets.MeasureButtonWidth(clearBtnText) + 8f;
                        if (canToggleHold) rightW += MsrNav.MeasureGhostButton(holdToggleTxt) + 8f;
                        if (canRecall) rightW += MsrNav.MeasureGhostButton("Recall") + 8f;

                        string countInfo = (d.Phase == MsrFreightDeliveryPhase.InTransit || d.Phase == MsrFreightDeliveryPhase.HoldingOrbit)
                            ? $"{d.TotalUnits:N0} units inbound"
                            : $"{d.DeliveredUnits:N0}/{d.TotalUnits:N0} delivered";
                        MsrKit.EntityTitle($"{d.FactionName} -> {d.PadName}", phaseBadge, badgeTone, rightW);

                        if (canClear || canToggleHold || canRecall)
                        {
                            ImGui.SameLine();
                            MsrImGuiWidgets.AlignRight(rightW, minGap: 8f);
                            bool drewAny = false;

                            if (canClear)
                            {
                                if (MsrImGuiWidgets.Button($"{clearBtnText}##Clear_{d.DeliveryId}", MsrImGuiStyle.ToneOrange) &&
                                    !ctx.GuardPreviewMutation(clearBtnText))
                                {
                                    if (ctx.Motherboard != null && !MsrUiRuntime.IsPreviewMode)
                                        ctx.Motherboard.SendGrantShuttleClearance(d.DeliveryId);
                                    else
                                        MsrTradingEngine.GrantShuttleClearance(d.DeliveryId, out _);
                                    localFb.Show($"{clearBtnText} sent for {d.FactionName} shuttle on '{d.PadName}'.", 4.0f, MsrImGuiStyle.StatusOk);
                                    ctx.RequestRefresh();
                                }
                                if (ImGui.IsItemHovered())
                                {
                                    string tip = d.Phase == MsrFreightDeliveryPhase.HoldingOrbit
                                        ? "Grant landing clearance once your hangar is depressurized and doors are open (or pulse Activate = 1 on the Landing Pad Data Connection)."
                                        : d.Phase == MsrFreightDeliveryPhase.AwaitingDeparture
                                            ? "Grant liftoff clearance once your hangar is depressurized and doors are open (or pulse Activate = 1 on the Landing Pad Data Connection)."
                                            : "Release the shuttle through the Taxi Hold hangar threshold (or pulse Activate = 1).";
                                    MsrImGuiWidgets.SetHoverHint(tip, MsrHintTone.Info, "CLEARANCE");
                                }
                                drewAny = true;
                            }

                            if (canToggleHold)
                            {
                                if (drewAny) ImGui.SameLine(0f, 6f);
                                if (MsrNav.GhostButton($"{holdToggleTxt}##Hold_{d.DeliveryId}", hoverTone: MsrTone.Info) &&
                                    !ctx.GuardPreviewMutation("Toggle Hangar Hold"))
                                {
                                    bool nextHold = !d.HoldForClearance;
                                    if (ctx.Motherboard != null && !MsrUiRuntime.IsPreviewMode)
                                        ctx.Motherboard.SendSetPadHangarControl(d.PadCenterRefId, nextHold);
                                    else
                                        MsrTradingEngine.SetPadHangarControl(d.PadCenterRefId, nextHold);
                                    localFb.Show(
                                        nextHold
                                            ? $"Hangar Control ON for '{d.PadName}' — shuttle will hold for landing/liftoff clearance."
                                            : $"Hangar Control OFF for '{d.PadName}' — shuttle will land & depart automatically.",
                                        4.0f, MsrImGuiStyle.AccentCyan);
                                    ctx.RequestRefresh();
                                }
                                if (ImGui.IsItemHovered())
                                    MsrImGuiWidgets.SetHoverHint("Toggle manual Hangar Clearance holds for this pad (saved per pad; compatible with IC10 Mode & Activate).", MsrHintTone.Info, "HANGAR");
                                drewAny = true;
                            }

                            if (canRecall)
                            {
                                if (drewAny) ImGui.SameLine(0f, 6f);
                                if (MsrNav.GhostButton($"Recall##Recall_{d.DeliveryId}", hoverTone: MsrTone.Danger) && !ctx.GuardPreviewMutation("Recall shuttle"))
                                {
                                    if (ctx.Motherboard != null && !MsrUiRuntime.IsPreviewMode)
                                        ctx.Motherboard.SendRecallFreightShuttle(d.DeliveryId);
                                    else
                                        MsrTradingEngine.RecallDelivery(d.DeliveryId, out _);
                                    localFb.Show($"Recalling {d.FactionName} shuttle from '{d.PadName}' (85% refund on remaining cargo)...", 4.5f, MsrImGuiStyle.StatusWarn);
                                    ctx.RequestRefresh();
                                }
                                if (ImGui.IsItemHovered())
                                    MsrImGuiWidgets.SetHoverHint("Recall the shuttle: 85% refund on cargo not yet delivered.", MsrHintTone.Warn, "RECALL");
                            }
                        }

                        string ctrlTag = d.HoldForClearance ? "Hangar Control (Manual Clearance)" : "Open Pad (Auto)";
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, $"{d.ShuttleType} shuttle  ·  {countInfo}  ·  {ctrlTag}");

                        float barFrac = d.Phase == MsrFreightDeliveryPhase.InTransit ? d.TransitFraction
                                      : (d.Phase == MsrFreightDeliveryPhase.HoldingOrbit || d.Phase == MsrFreightDeliveryPhase.AwaitingDeparture) ? 1f
                                      : d.ProgressFraction;
                        string barOverlay = string.IsNullOrEmpty(d.StatusNote)
                            ? $"{d.DeliveredUnits:N0}/{d.TotalUnits:N0}"
                            : d.StatusNote;
                        MsrImGuiWidgets.UsageBar(barFrac, barOverlay, stripeCol);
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
            string priceHeader = route.IsGasTankerRoute ? "Price / 100m" : "Price / unit";
            float cellPadX = ImGui.GetStyle().CellPadding.x * 2f + 16f;

            float itemW = ImGui.CalcTextSize("Item").x;
            float catW = ImGui.CalcTextSize("Category").x;
            float noteW = ImGui.CalcTextSize("Notes").x;
            float priceW = Mathf.Max(ImGui.CalcTextSize(priceHeader).x, ImGui.CalcTextSize("99,999 Cr").x);
            for (int i = 0; i < items.Count; i++)
            {
                MsrTradingCatalogItem it = items[i];
                if (!string.IsNullOrEmpty(it.DisplayName))
                {
                    float iw = ImGui.CalcTextSize(it.DisplayName).x;
                    if (iw > itemW) itemW = iw;
                }
                if (!string.IsNullOrEmpty(it.Category))
                {
                    float cw = ImGui.CalcTextSize(it.Category).x;
                    if (cw > catW) catW = cw;
                }
                if (!string.IsNullOrEmpty(it.Note))
                {
                    float nw = ImGui.CalcTextSize(it.Note).x;
                    if (nw > noteW) noteW = nw;
                }
                int p = MsrTradingCatalog.GetEffectiveUnitPrice(it);
                if (p >= 100_000)
                {
                    float pw = ImGui.CalcTextSize($"{p:N0} Cr").x;
                    if (pw > priceW) priceW = pw;
                }
            }

            float itemWeight = Mathf.Max(140f, itemW + cellPadX);
            float noteWeight = Mathf.Max(160f, noteW + cellPadX);
            float catColW = Mathf.Max(108f, Mathf.Ceil(catW + cellPadX));
            float priceColW = Mathf.Max(110f, Mathf.Ceil(priceW + cellPadX));
            float actColW = MsrKit.MeasureRowAction(commissioned ? "In cart · 9,999" : "Locked") + 16f;

            _catCols[0] = MsrTableColumn.Stretch("Item", itemWeight);
            _catCols[1] = MsrTableColumn.Fixed("Category", catColW);
            _catCols[2] = MsrTableColumn.Stretch("Notes", noteWeight);
            _catCols[3] = MsrTableColumn.Fixed(priceHeader, priceColW);
            _catCols[4] = MsrTableColumn.Actions(actColW, "##order");

            if (!MsrKit.BeginDataTable("##TradingCatalogTbl", _catCols, maxHeight: Mathf.Max(90f, height), alignToFrame: true))
                return;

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

                MsrKit.DataRow(i, selected: cartQty > 0);
                MsrKit.CellText(it.DisplayName, MsrImGuiStyle.TextPrimary);

                Vector4 catCol = it.RequiresRefrigerated ? MsrImGuiStyle.AccentCyan
                               : it.CargoKind == MsrFreightCargoKind.BulkGas ? MsrImGuiStyle.UnitStorage
                               : it.Genes != null ? MsrImGuiStyle.StatusOk
                               : MsrImGuiStyle.TextSecondary;
                MsrKit.CellText(it.Category, catCol);
                MsrKit.CellText(it.Note, MsrImGuiStyle.TextMuted, it.Note, it.DisplayName);
                MsrKit.CellRight($"{MsrTradingCatalog.GetEffectiveUnitPrice(it):N0} Cr", MsrImGuiStyle.TextPrimary);

                if (!commissioned)
                {
                    MsrKit.CellSingleAction($"##ord_{it.ItemId}", "Locked", MsrTone.Info, disabled: true);
                }
                else
                {
                    // In-cart rows are highlighted and their action is "on"; others are a quiet ghost action
                    string lbl = cartQty > 0 ? $"In cart · {cartQty:N0}" : "Order...";
                    if (MsrKit.CellSingleAction($"##ord_{it.ItemId}", lbl, MsrTone.Brand, active: cartQty > 0))
                        ctx.FreightOrderPopup.OpenForItem(route.RouteId, it.ItemId, onOrderDispatched);
                }

                MsrKit.EndDataRow();
            }

            MsrKit.EndDataTable();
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

        private static string FormatDeliveryPhaseBadge(MsrFreightDeliveryPhase phase, bool holdForClearance)
        {
            switch (phase)
            {
                case MsrFreightDeliveryPhase.InTransit:         return "IN TRANSIT";
                case MsrFreightDeliveryPhase.HoldingOrbit:      return "ORBIT HOLD";
                case MsrFreightDeliveryPhase.Approaching:       return "APPROACHING";
                case MsrFreightDeliveryPhase.Landing:           return "LANDING";
                case MsrFreightDeliveryPhase.OpeningDoors:      return "DOCKING";
                case MsrFreightDeliveryPhase.Unloading:         return "UNLOADING";
                case MsrFreightDeliveryPhase.PausedVendingFull: return "VENDING FULL";
                case MsrFreightDeliveryPhase.PausedAtmosphere:  return holdForClearance ? "AWAIT ATMOS" : "ATMOS LOST";
                case MsrFreightDeliveryPhase.PausedPipeFull:    return "PIPE FULL";
                case MsrFreightDeliveryPhase.AwaitingDeparture: return "READY LIFTOFF";
                case MsrFreightDeliveryPhase.ClosingDoors:      return "SEALING";
                case MsrFreightDeliveryPhase.Departing:         return "DEPARTING";
                default:                                        return "COMPLETE";
            }
        }
    }
}
