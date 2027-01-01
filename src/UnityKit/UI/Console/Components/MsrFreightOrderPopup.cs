using System;
using System.Collections.Generic;
using Assets.Scripts;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Centered floating modal popup (<see cref="IMsrPopupWindow"/>) for selecting exact single-unit
    /// cargo quantities (slider + numeric input + quick-step &amp; stack buttons), combining multiple
    /// items from one Faction onto a single manifest, verifying wired Landing Pad readiness, inspecting
    /// orbital transit ETA, and dispatching the cargo shuttle.
    /// </summary>
    internal sealed class MsrFreightOrderPopup : IMsrPopupWindow
    {
        private readonly Dictionary<string, int> _cartByItemId = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private readonly List<MsrFreightManifestLine> _manifestScratch = new List<MsrFreightManifestLine>(16);
        private readonly MsrTableColumn[] _manifestCols = new MsrTableColumn[5];
        private string _cartRouteId = string.Empty;
        private string _focusItemId = string.Empty;
        private bool _isOpen;
        private int _focusVersion;
        private Action<string> _onDispatched;
        private MsrTimedBanner _feedback;

        public string WindowId => "MsrFreightOrderPopup";
        public bool IsOpen => _isOpen;
        public int FocusVersion => _focusVersion;
        public string CartRouteId => _cartRouteId;

        public void Close()
        {
            _isOpen = false;
            _onDispatched = null;
        }

        public void Reset()
        {
            Close();
            _cartByItemId.Clear();
            _manifestScratch.Clear();
            _cartRouteId = string.Empty;
            _focusItemId = string.Empty;
            _feedback.Clear();
        }

        public void ClearCart()
        {
            _cartByItemId.Clear();
        }

        public bool TryHandleEscape()
        {
            if (!_isOpen) return false;
            Close();
            return true;
        }

        public int GetItemQuantity(string routeId, string itemId)
        {
            if (!string.Equals(_cartRouteId, routeId, StringComparison.OrdinalIgnoreCase))
                return 0;
            return !string.IsNullOrEmpty(itemId) && _cartByItemId.TryGetValue(itemId, out int q) ? q : 0;
        }

        public void GetCartSummary(string routeId, out int lineCount, out int totalUnits, out int totalStacks, out int totalCostCr)
        {
            lineCount = 0;
            totalUnits = 0;
            totalStacks = 0;
            totalCostCr = 0;
            if (!string.Equals(_cartRouteId, routeId, StringComparison.OrdinalIgnoreCase))
                return;

            foreach (var kv in _cartByItemId)
            {
                if (kv.Value <= 0) continue;
                MsrTradingCatalogItem it = MsrTradingCatalog.FindItem(kv.Key);
                if (it == null) continue;
                lineCount++;
                totalUnits += kv.Value;
                totalStacks += it.ComputeRequiredStacks(kv.Value);
                totalCostCr += kv.Value * MsrTradingCatalog.GetEffectiveUnitPrice(it);
            }
        }

        public void EnsureRouteCart(string routeId)
        {
            if (!string.Equals(_cartRouteId, routeId, StringComparison.OrdinalIgnoreCase))
            {
                _cartByItemId.Clear();
                _cartRouteId = routeId ?? string.Empty;
                _focusItemId = string.Empty;
            }
        }

        /// <summary>
        /// Opens the Freight Order modal focused on a specific catalog item (pre-seeding 1 unit or 1 stack
        /// if the item isn't yet in the manifest so the player can tweak and dispatch immediately).
        /// </summary>
        public void OpenForItem(string routeId, string itemId, Action<string> onDispatched = null)
        {
            EnsureRouteCart(routeId);
            _focusItemId = itemId ?? string.Empty;
            _onDispatched = onDispatched;
            _feedback.Clear();

            if (!string.IsNullOrEmpty(_focusItemId) && (!_cartByItemId.TryGetValue(_focusItemId, out int cur) || cur <= 0))
            {
                MsrTradingCatalogItem cat = MsrTradingCatalog.FindItem(_focusItemId);
                if (cat != null)
                {
                    // Start cleanly at 1 full stack for bulk raw ores/ice (or 1 single unit for individual items/seeds/filters)
                    int defaultQty = cat.CargoKind == MsrFreightCargoKind.SolidItem && cat.MaxStackSize >= 20 ? cat.MaxStackSize : 1;
                    _cartByItemId[_focusItemId] = defaultQty;
                }
            }

            _isOpen = true;
            _focusVersion++;
        }

        /// <summary>
        /// Opens the Freight Order modal showing the current staged manifest for the route.
        /// </summary>
        public void OpenForManifest(string routeId, Action<string> onDispatched = null)
        {
            EnsureRouteCart(routeId);
            _onDispatched = onDispatched;
            _feedback.Clear();

            if (string.IsNullOrEmpty(_focusItemId))
            {
                foreach (var kv in _cartByItemId)
                {
                    if (kv.Value > 0) { _focusItemId = kv.Key; break; }
                }
                if (string.IsNullOrEmpty(_focusItemId))
                {
                    var items = MsrTradingCatalog.GetItemsForRoute(_cartRouteId);
                    if (items.Count > 0) _focusItemId = items[0].ItemId;
                }
            }

            _isOpen = true;
            _focusVersion++;
        }

        public void Draw(MsrConsoleContext ctx)
        {
            if (!_isOpen || ctx == null || ctx.Snapshot == null) return;

            MsrTradingRouteDef route = MsrTradingCatalog.FindRoute(_cartRouteId);
            if (route == null)
            {
                Close();
                return;
            }

            MsrNetworkSnapshot snap = ctx.Snapshot;
            float sw = MsrUiRuntime.ScreenWidth;
            float sh = MsrUiRuntime.ScreenHeight;
            float fontPx = ImGui.GetFontSize();
            float w = Mathf.Clamp(Mathf.Max(1180f, fontPx * 58f), 760f, sw * 0.92f);
            float h = Mathf.Clamp(Mathf.Max(740f, fontPx * 34f), 500f, sh * 0.88f);

            ImGui.SetNextWindowSize(new Vector2(w, h), ImGuiCond.Appearing);
            ImGui.SetNextWindowPos(new Vector2((sw - w) * 0.5f, (sh - h) * 0.5f), ImGuiCond.Appearing);
            ImGui.SetNextWindowSizeConstraints(new Vector2(640f, 420f), new Vector2(sw * 0.95f, sh * 0.92f));

            bool keepOpen = _isOpen;
            string title = $"Orbital Freight Order — {route.FactionName} ({route.RouteTitle})###MsrFreightOrderPopup";
            bool expanded = ImGui.Begin(title, ref keepOpen, ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoCollapse);
            try
            {
                if (!keepOpen)
                {
                    Close();
                    return;
                }
                if (!expanded) return;

                MsrImGuiWidgets.BeginConsoleFrameHints();
                _feedback.Draw();
                if (_feedback.IsActive) ImGui.Spacing();

                // Resolve focus item & build manifest list
                var routeItems = MsrTradingCatalog.GetItemsForRoute(route.RouteId);
                MsrTradingCatalogItem focusItem = MsrTradingCatalog.FindItem(_focusItemId);
                if (focusItem == null || !string.Equals(focusItem.RouteId, route.RouteId, StringComparison.OrdinalIgnoreCase))
                {
                    focusItem = routeItems.Count > 0 ? routeItems[0] : null;
                    _focusItemId = focusItem != null ? focusItem.ItemId : string.Empty;
                }

                RebuildManifestScratch(route.RouteId);
                MsrLandingPadSnapshot selectedPad = ResolveSelectedPad(ctx, snap);

                bool canDispatch = MsrTradingEngine.CanDispatchOrder(
                    snap, selectedPad, route, _manifestScratch,
                    out int totalUnits, out int totalStacks, out int totalCostCr,
                    out MsrPadSizeTier reqPadSize, out ShuttleType shuttleType, out string blockReason);

                float transitSec = MsrTradingCatalog.GetTransitDurationSeconds(reqPadSize);
                int padMaxStacks = selectedPad != null
                    ? MsrTradingCatalog.GetMaxCargoStacksForPad(selectedPad.MaxPadSize, route.IsGasTankerRoute)
                    : MsrTradingCatalog.GetMaxCargoStacksForPad(MsrPadSizeTier.Large, route.IsGasTankerRoute);

                // Calculate exact dynamic footer height so the Dispatch button is NEVER clipped or scrolled off!
                float lineH = MsrImGuiWidgets.LineHeight;
                float frameH = MsrImGuiWidgets.FrameHeight;
                float spY = ImGui.GetStyle().ItemSpacing.y;
                float footerH = frameH + lineH + spY * 2f + 26f;
                float bodyH = Mathf.Max(180f, ImGui.GetContentRegionAvail().y - footerH - spY * 2f);

                if (ImGui.BeginChild("##FreightPopupBody", new Vector2(0f, bodyH), false))
                {
                    // 1. Focus Item Quantity Selector Card
                    if (focusItem != null)
                    {
                        DrawFocusItemCard(route, focusItem, routeItems, selectedPad, padMaxStacks);
                        ImGui.Spacing();
                    }

                    // 2. Staged Manifest Summary Table
                    DrawStagedManifestCard(route, totalUnits, totalStacks, totalCostCr, padMaxStacks, shuttleType, transitSec);
                    ImGui.Spacing();

                    // 3. Target Landing Pad & Readiness Card
                    DrawTargetPadCard(ctx, snap, route, selectedPad, reqPadSize, totalStacks, transitSec);
                }
                ImGui.EndChild();

                ImGui.Spacing();

                // 4. Sticky Bottom Dispatch Bar (ALWAYS visible!)
                DrawFooterBar(
                    ctx, snap, route, selectedPad, canDispatch,
                    totalUnits, totalStacks, totalCostCr, reqPadSize, shuttleType, transitSec, blockReason);
            }
            finally
            {
                ImGui.End();
            }
        }

        private void DrawFocusItemCard(
            MsrTradingRouteDef route,
            MsrTradingCatalogItem item,
            List<MsrTradingCatalogItem> routeItems,
            MsrLandingPadSnapshot selectedPad,
            int padMaxStacks)
        {
            _cartByItemId.TryGetValue(item.ItemId, out int qty);
            int maxStack = Math.Max(1, item.MaxStackSize);
            int maxSliderQty = item.CargoKind == MsrFreightCargoKind.BulkGas
                ? Math.Max(10, padMaxStacks)
                : Math.Max(maxStack * 2, Math.Min(padMaxStacks * maxStack, maxStack * 20));
            int reqStacks = item.ComputeRequiredStacks(qty);
            int unitPrice = MsrTradingCatalog.GetEffectiveUnitPrice(item);
            int lineCost = qty * unitPrice;

            MsrImGuiWidgets.FramedCard(
                "FreightFocusItemCard",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.Border,
                MsrImGuiStyle.AccentOrange,
                4f,
                padR =>
                {
                    // Header row: Item picker combo + unit price & pack ratio
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "Select Item:");
                    ImGui.SameLine(0f, 8f);
                    string itemPrev = $"{item.DisplayName}  ({unitPrice:N0} Cr)";
                    float focusComboMaxW = Mathf.Max(380f, ImGui.GetFontSize() * 22f);
                    if (MsrImGuiWidgets.BeginAutoCombo("##FreightFocusCombo", itemPrev, minWidth: 260f, maxWidth: focusComboMaxW))
                    {
                        for (int i = 0; i < routeItems.Count; i++)
                        {
                            MsrTradingCatalogItem cand = routeItems[i];
                            _cartByItemId.TryGetValue(cand.ItemId, out int cq);
                            string cTag = cq > 0 ? $"  [In Cart: {cq}]" : string.Empty;
                            string lbl = $"{cand.DisplayName} — {MsrTradingCatalog.GetEffectiveUnitPrice(cand):N0} Cr ({cand.Category}){cTag}##fi_{cand.ItemId}";
                            if (ImGui.Selectable(lbl, string.Equals(cand.ItemId, item.ItemId, StringComparison.OrdinalIgnoreCase)))
                                _focusItemId = cand.ItemId;
                        }
                        ImGui.EndCombo();
                    }

                    ImGui.SameLine(0f, 12f);
                    string packDesc = item.CargoKind == MsrFreightCargoKind.BulkGas
                        ? $"{item.GasMolesPerUnit:F0} mol/lot · {unitPrice:N0} Cr/lot"
                        : (maxStack > 1
                            ? $"{unitPrice:N0} Cr / unit  ·  Packs {maxStack} per Vending slot"
                            : $"{unitPrice:N0} Cr / unit  ·  1 per Vending slot");
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary, packDesc, Mathf.Max(140f, ImGui.GetContentRegionAvail().x - padR));

                    ImGui.Spacing();

                    // Slider + Direct numeric input row
                    float inputW = Mathf.Max(120f, Mathf.Ceil(ImGui.CalcTextSize("99,999").x + MsrImGuiWidgets.FrameHeight * 2f + 24f));
                    float sliderW = Mathf.Max(180f, ImGui.GetContentRegionAvail().x - inputW - padR - 12f);
                    ImGui.PushItemWidth(sliderW);
                    int sliderVal = Mathf.Clamp(qty, 0, maxSliderQty);
                    string sliderFmt = item.CargoKind == MsrFreightCargoKind.BulkGas ? "%d lots" : "%d units";
                    if (ImGui.SliderInt("##FreightQtySlider", ref sliderVal, 0, maxSliderQty, sliderFmt))
                        SetItemQty(item.ItemId, sliderVal);
                    ImGui.PopItemWidth();

                    ImGui.SameLine(0f, 8f);
                    ImGui.PushItemWidth(inputW);
                    int inputVal = qty;
                    if (ImGui.InputInt("##FreightQtyInput", ref inputVal, 1, maxStack))
                        SetItemQty(item.ItemId, Mathf.Clamp(inputVal, 0, Math.Max(maxSliderQty, 4000)));
                    ImGui.PopItemWidth();

                    ImGui.Spacing();

                    // Quick-step buttons row (auto-measured widths so high-DPI labels never clip)
                    if (maxStack >= 10)
                    {
                        if (MsrImGuiWidgets.ControlButton($"-{maxStack}##q_ms", MsrImGuiStyle.ToneDark, disabled: qty <= 0))
                            SetItemQty(item.ItemId, Math.Max(0, qty - maxStack));
                        ImGui.SameLine(0f, 4f);
                    }
                    if (MsrImGuiWidgets.ControlButton("-10##q_m10", MsrImGuiStyle.ToneDark, disabled: qty <= 0))
                        SetItemQty(item.ItemId, Math.Max(0, qty - 10));
                    ImGui.SameLine(0f, 4f);
                    if (MsrImGuiWidgets.ControlButton("-1##q_m1", MsrImGuiStyle.ToneDark, disabled: qty <= 0))
                        SetItemQty(item.ItemId, Math.Max(0, qty - 1));
                    ImGui.SameLine(0f, 8f);
                    if (MsrImGuiWidgets.Button("+1##q_p1", MsrImGuiStyle.TonePrimary))
                        SetItemQty(item.ItemId, qty + 1);
                    ImGui.SameLine(0f, 4f);
                    if (MsrImGuiWidgets.Button("+10##q_p10", MsrImGuiStyle.TonePrimary))
                        SetItemQty(item.ItemId, qty + 10);
                    if (maxStack > 1)
                    {
                        ImGui.SameLine(0f, 4f);
                        if (MsrImGuiWidgets.Button($"+1 Stack ({maxStack})##q_ps", MsrImGuiStyle.TonePrimary))
                            SetItemQty(item.ItemId, qty + maxStack);
                        ImGui.SameLine(0f, 4f);
                        if (MsrImGuiWidgets.Button($"+5 Stacks ({maxStack * 5})##q_p5s", MsrImGuiStyle.ToneDark))
                            SetItemQty(item.ItemId, qty + maxStack * 5);
                    }
                    else
                    {
                        ImGui.SameLine(0f, 4f);
                        if (MsrImGuiWidgets.Button("+5##q_p5", MsrImGuiStyle.TonePrimary))
                            SetItemQty(item.ItemId, qty + 5);
                    }

                    ImGui.SameLine(0f, 10f);
                    if (MsrImGuiWidgets.ControlButton("Remove##q_clr", MsrImGuiStyle.ToneDanger, disabled: qty <= 0))
                        SetItemQty(item.ItemId, 0);

                    // Live pack calculation line
                    ImGui.Spacing();
                    string stackBreakdown = FormatStackBreakdown(item, qty, reqStacks);
                    MsrImGuiWidgets.TextEllipsis(
                        qty > 0 ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.TextMuted,
                        qty > 0
                            ? $"Selected Line: {qty:N0}x {item.DisplayName}  =  {stackBreakdown}  ·  Subtotal: {lineCost:N0} Cr"
                            : $"Quantity is 0 — use slider or buttons above to add {item.DisplayName} to this shuttle's manifest.",
                        Mathf.Max(180f, ImGui.GetContentRegionAvail().x - padR));
                });
        }

        private void DrawStagedManifestCard(
            MsrTradingRouteDef route,
            int totalUnits,
            int totalStacks,
            int totalCostCr,
            int padMaxStacks,
            ShuttleType shuttleType,
            float transitSec)
        {
            string unitWord = route.IsGasTankerRoute
                ? (totalStacks == 1 ? "tanker lot" : "tanker lots")
                : (totalStacks == 1 ? "Vending stack" : "Vending stacks");
            string capWord = route.IsGasTankerRoute ? "tanker lots" : "Vending stacks";
            MsrImGuiWidgets.FramedCard(
                "FreightManifestCard",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.Border,
                MsrImGuiStyle.AccentCyan,
                4f,
                padR =>
                {
                    MsrImGuiWidgets.Badge("SHUTTLE MANIFEST", MsrImGuiStyle.AccentCyan);
                    ImGui.SameLine(0f, 8f);
                    MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextPrimary,
                        $"{_manifestScratch.Count} item type(s) · {totalUnits:N0} total units · {totalStacks} {unitWord} · {totalCostCr:N0} Cr",
                        Mathf.Max(160f, ImGui.GetContentRegionAvail().x - padR - 140f));

                    float holdFrac = padMaxStacks > 0 ? Mathf.Clamp01((float)totalStacks / padMaxStacks) : 0f;
                    Vector4 holdCol = totalStacks > padMaxStacks ? MsrImGuiStyle.StatusErr
                                    : holdFrac >= 0.85f ? MsrImGuiStyle.StatusWarn
                                    : MsrImGuiStyle.AccentCyan;
                    string holdOverlay = $"{shuttleType} Hold: {totalStacks}/{padMaxStacks} {capWord}  ·  Orbital Transit: {FormatEta(transitSec)}";
                    MsrImGuiWidgets.UsageBar(holdFrac, holdOverlay, holdCol);
                    ImGui.Spacing();

                    if (_manifestScratch.Count == 0)
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "Manifest is empty — select an item above and set a quantity.");
                        return;
                    }

                    float tblH = Mathf.Clamp(_manifestScratch.Count * (MsrKit.DataRowHeight + 4f) + MsrImGuiWidgets.LineHeight + 16f, 64f, 155f);
                    float cellPadX = ImGui.GetStyle().CellPadding.x * 2f + 16f;
                    float qtyW = Mathf.Max(78f, Mathf.Ceil(Mathf.Max(ImGui.CalcTextSize("Qty").x, ImGui.CalcTextSize("9,999").x) + cellPadX));
                    float packedW = Mathf.Max(110f, Mathf.Ceil(Mathf.Max(ImGui.CalcTextSize("Packed").x, ImGui.CalcTextSize("99 stacks").x) + cellPadX));
                    float subW = Mathf.Max(110f, Mathf.Ceil(Mathf.Max(ImGui.CalcTextSize("Subtotal").x, ImGui.CalcTextSize("999,999 Cr").x) + cellPadX));
                    float actW = MsrKit.MeasureRowActionsWidth("Edit", "Remove") + 16f;
                    _manifestCols[0] = MsrTableColumn.Stretch("Item", 2.2f);
                    _manifestCols[1] = MsrTableColumn.Fixed("Qty", qtyW);
                    _manifestCols[2] = MsrTableColumn.Fixed("Packed", packedW);
                    _manifestCols[3] = MsrTableColumn.Fixed("Subtotal", subW);
                    _manifestCols[4] = MsrTableColumn.Actions(actW, "##edit");

                    if (MsrKit.BeginDataTable("##PopupManifestTbl", _manifestCols, maxHeight: tblH))
                    {
                        for (int i = 0; i < _manifestScratch.Count; i++)
                        {
                            MsrFreightManifestLine ln = _manifestScratch[i];
                            MsrTradingCatalogItem cat = MsrTradingCatalog.FindItem(ln.ItemId);
                            int st = cat != null ? cat.ComputeRequiredStacks(ln.OrderedUnits) : ln.OrderedUnits;
                            bool isFocus = string.Equals(ln.ItemId, _focusItemId, StringComparison.OrdinalIgnoreCase);

                            MsrKit.DataRow(i, selected: isFocus);
                            MsrKit.CellText(ln.DisplayName, isFocus ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.TextPrimary);
                            MsrKit.CellRight($"{ln.OrderedUnits:N0}", MsrImGuiStyle.TextPrimary);
                            string stLbl = route.IsGasTankerRoute ? $"{st} lot{(st == 1 ? "" : "s")}" : $"{st} stack{(st == 1 ? "" : "s")}";
                            MsrKit.CellText(stLbl, MsrImGuiStyle.AccentCyan);
                            MsrKit.CellRight($"{ln.OrderedUnits * ln.PricePerUnitCr:N0} Cr", MsrImGuiStyle.AccentOrange);

                            int act = MsrKit.CellActions(
                                "##mAct",
                                MsrAction.Ghost("##ed", "Edit", MsrTone.Brand, active: isFocus),
                                MsrAction.Danger("##rm", "Remove", hint: $"Remove {ln.DisplayName} from manifest."));
                            if (act == 0) _focusItemId = ln.ItemId;
                            else if (act == 1) _cartByItemId.Remove(ln.ItemId);

                            MsrKit.EndDataRow();
                        }
                        MsrKit.EndDataTable();
                    }
                });
        }

        private static void DrawTargetPadCard(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrTradingRouteDef route,
            MsrLandingPadSnapshot selectedPad,
            MsrPadSizeTier reqPadSize,
            int totalStacks,
            float transitSec)
        {
            MsrImGuiWidgets.FramedCard(
                "FreightPadCard",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.Border,
                selectedPad != null && selectedPad.IsOperational && selectedPad.IsFree ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusWarn,
                4f,
                padR =>
                {
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, "Target Landing Pad:");
                    ImGui.SameLine(0f, 8f);

                    if (snap.LandingPads.Count == 0)
                    {
                        MsrImGuiWidgets.Badge("NO PAD WIRED", MsrImGuiStyle.StatusWarn);
                        ImGui.SameLine(0f, 8f);
                        MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextMuted,
                            "Wire a Landing Pad Data/Power Connection + powered Vending Machine onto this Data Cable network.",
                            Mathf.Max(140f, ImGui.GetContentRegionAvail().x - padR));
                        return;
                    }

                    string padPrev = selectedPad != null
                        ? selectedPad.PadName
                        : "— Select Wired Pad —";
                    float padComboMaxW = Mathf.Max(340f, ImGui.GetFontSize() * 18f);
                    if (MsrImGuiWidgets.BeginAutoCombo("##PopupPadCombo", padPrev, minWidth: 220f, maxWidth: padComboMaxW))
                    {
                        for (int i = 0; i < snap.LandingPads.Count; i++)
                        {
                            MsrLandingPadSnapshot p = snap.LandingPads[i];
                            if (p == null) continue;
                            string atm = p.IsBreathableHangar ? "Breathable" : "Vacuum";
                            string busy = p.IsFree ? "FREE" : "BUSY";
                            string opt = $"{p.PadName} [{MsrTradingCatalog.FormatPadSize(p.MaxPadSize)} · {atm} · {p.TotalFreeSlots} free · {busy}]##ppad_{p.PadCenterRefId}";
                            if (ImGui.Selectable(opt, selectedPad != null && p.PadCenterRefId == selectedPad.PadCenterRefId))
                            {
                                ctx.SelectedTradingPadRefId = p.PadCenterRefId;
                                selectedPad = p;
                            }
                        }
                        ImGui.EndCombo();
                    }

                    if (selectedPad != null)
                    {
                        ImGui.SameLine(0f, 8f);
                        bool sizeOk = selectedPad.MaxPadSize >= reqPadSize;
                        MsrImGuiWidgets.Badge(MsrTradingCatalog.FormatPadSize(selectedPad.MaxPadSize),
                            sizeOk ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusErr);
                        ImGui.SameLine(0f, 5f);

                        if (route.RequiresBreathableHangar || selectedPad.IsBreathableHangar)
                        {
                            MsrImGuiWidgets.Badge(
                                selectedPad.IsBreathableHangar ? "BREATHABLE OK" : "PRESSURIZE ON ARRIVAL",
                                selectedPad.IsBreathableHangar ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusWarn);
                            if (ImGui.IsItemHovered() && !selectedPad.IsBreathableHangar)
                                MsrImGuiWidgets.SetHoverHint("Vacuum hangar is ready to open doors for landing. After touchdown, seal and pressurize to breathable O2 so the shuttle opens its cargo bay.", MsrHintTone.Info, "HANGAR");
                            ImGui.SameLine(0f, 5f);
                        }

                        if (route.IsGasTankerRoute)
                        {
                            MsrImGuiWidgets.Badge(
                                selectedPad.HasGasConnector ? $"GAS PUMP ({selectedPad.PadPipePressureKpa / 1000f:F1} MPa)" : "NO GAS PUMP",
                                selectedPad.HasGasConnector ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusErr);
                        }
                        else if (route.RequiresRefrigeratedVending)
                        {
                            MsrImGuiWidgets.Badge(
                                selectedPad.RefrigeratedVendingCount > 0 ? $"FRIDGE {selectedPad.RefrigeratedFreeSlots}/{selectedPad.RefrigeratedTotalSlots}" : "NO FRIDGE VENDING",
                                selectedPad.RefrigeratedFreeSlots > 0 ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusErr);
                        }
                        else
                        {
                            MsrImGuiWidgets.Badge(
                                selectedPad.TotalVendingCount > 0 ? $"VENDING {selectedPad.TotalFreeSlots}/{selectedPad.TotalVendingSlots}" : "NO VENDING",
                                selectedPad.TotalFreeSlots > 0 ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusErr);
                        }

                        if (!selectedPad.IsFree)
                        {
                            ImGui.SameLine(0f, 5f);
                            MsrImGuiWidgets.Badge("BUSY", MsrImGuiStyle.StatusWarn);
                        }

                        float estUnloadSec = totalStacks * (route.IsGasTankerRoute ? MsrTradingEngine.GasUnloadIntervalSec : MsrTradingEngine.SolidUnloadIntervalSec);
                        MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextSecondary,
                            $"{selectedPad.AtmosphereNote}  ·  Std Vending: {selectedPad.StandardFreeSlots}/{selectedPad.StandardTotalSlots}  ·  Refrig: {selectedPad.RefrigeratedFreeSlots}/{selectedPad.RefrigeratedTotalSlots}  ·  Est. Transit {FormatEta(transitSec)} + ~{FormatEta(estUnloadSec)} unload",
                            Mathf.Max(180f, ImGui.GetContentRegionAvail().x - padR));

                        ImGui.Spacing();
                        bool defaultHold = route.RequiresBreathableHangar || selectedPad.HasTaxiThreshold || selectedPad.IsBreathableHangar;
                        bool hangarCtrl = MsrTradingEngine.GetPadHangarControl(selectedPad.PadCenterRefId, defaultIfUnset: defaultHold);
                        if (ctx.ViewOnly) ImGui.BeginDisabled(true);
                        if (ImGui.Checkbox("Hangar Control — Hold in Orbit & Before Liftoff##PopupHangarCtrl", ref hangarCtrl) &&
                            !ctx.GuardPreviewMutation("Toggle Hangar Control"))
                        {
                            selectedPad.HangarControlEnabled = hangarCtrl;
                            if (ctx.Motherboard != null && !MsrUiRuntime.IsPreviewMode)
                                ctx.Motherboard.SendSetPadHangarControl(selectedPad.PadCenterRefId, hangarCtrl);
                            else
                                MsrTradingEngine.SetPadHangarControl(selectedPad.PadCenterRefId, hangarCtrl);
                            ctx.RequestRefresh();
                        }
                        if (ctx.ViewOnly) ImGui.EndDisabled();
                        if (ImGui.IsItemHovered())
                        {
                            MsrImGuiWidgets.SetHoverHint(
                                "When checked, shuttles hold in orbit before landing and on-pad after unloading so you can depressurize/pressurize your hangar. Release via Console or IC10 Activate = 1 (Landing Pad Mode: 3 = Holding, 2 = Moving, 4 = Landed).",
                                MsrHintTone.Info, "HANGAR / IC10");
                        }
                        ImGui.SameLine(0f, 10f);
                        MsrImGuiWidgets.TextColored(
                            hangarCtrl ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.TextMuted,
                            hangarCtrl ? "Console or IC10 Activate=1" : "Auto Land & Depart (Open Pad)");
                    }
                });
        }

        private void DrawFooterBar(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrTradingRouteDef route,
            MsrLandingPadSnapshot selectedPad,
            bool canDispatch,
            int totalUnits,
            int totalStacks,
            int totalCostCr,
            MsrPadSizeTier reqPadSize,
            ShuttleType shuttleType,
            float transitSec,
            string blockReason)
        {
            Vector4 accent = canDispatch ? MsrImGuiStyle.StatusOk : (totalUnits > 0 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.Border);

            MsrImGuiWidgets.FramedCard(
                "FreightPopupFooter",
                MsrImGuiStyle.CardBg,
                accent,
                accent,
                4f,
                padR =>
                {
                    string keepLbl = "Keep in Cart##FrPopKeep";
                    string clrLbl = "Clear All##FrPopClr";
                    string dispLbl = totalUnits > 0
                        ? $"Dispatch {shuttleType} ({totalCostCr:N0} Cr)##FrPopDisp"
                        : "Dispatch Shuttle##FrPopDisp";

                    float btnsW = MsrImGuiWidgets.MeasureButtonWidth(keepLbl)
                                + MsrImGuiWidgets.MeasureButtonWidth(clrLbl)
                                + MsrImGuiWidgets.MeasureButtonWidth(dispLbl)
                                + 20f + padR;
                    float leftW = Mathf.Max(140f, ImGui.GetContentRegionAvail().x - btnsW);

                    if (canDispatch)
                    {
                        MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.StatusOk,
                            $"Ready: {totalUnits:N0} unit(s) ({totalStacks} stacks) -> {selectedPad.PadName} · Transit {FormatEta(transitSec)}",
                            leftW);
                    }
                    else
                    {
                        MsrImGuiWidgets.TextEllipsis(totalUnits > 0 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextMuted,
                            totalUnits > 0 ? $"Blocked: {blockReason}" : "Set quantity > 0 above to dispatch a shuttle.",
                            leftW);
                    }

                    ImGui.SameLine();
                    MsrImGuiWidgets.AlignRight(btnsW, minGap: 8f);
                    if (MsrImGuiWidgets.Button(keepLbl, MsrImGuiStyle.ToneDark))
                        Close();

                    ImGui.SameLine(0f, 6f);
                    if (MsrImGuiWidgets.ControlButton(clrLbl, MsrImGuiStyle.ToneDark, disabled: totalUnits <= 0))
                        _cartByItemId.Clear();

                    ImGui.SameLine(0f, 6f);
                    if (ctx.ControlButton(dispLbl, canDispatch ? MsrImGuiStyle.ToneOrange : MsrImGuiStyle.ToneDark, disabled: !canDispatch))
                    {
                        if (ctx.Motherboard != null && !MsrUiRuntime.IsPreviewMode)
                        {
                            MsrRack12U anchor = ctx.GetAnchorRackForSnapshot(snap);
                            ctx.Motherboard.SendDispatchFreightOrder(anchor, selectedPad.PadCenterRefId, route.RouteId, _manifestScratch);
                            string msg = $"Dispatched {route.FactionName} {shuttleType} ({totalUnits:N0} units · {totalCostCr:N0} Cr) -> {selectedPad.PadName} · ETA {FormatEta(transitSec)}!";
                            _cartByItemId.Clear();
                            Action<string> cb = _onDispatched;
                            Close();
                            cb?.Invoke(msg);
                            ctx.RequestRefresh();
                        }
                        else if (MsrTradingEngine.DispatchOrder(snap, selectedPad.PadCenterRefId, route.RouteId, _manifestScratch, out string fbMsg))
                        {
                            _cartByItemId.Clear();
                            Action<string> cb = _onDispatched;
                            Close();
                            cb?.Invoke(fbMsg);
                            ctx.RequestRefresh();
                        }
                        else
                        {
                            _feedback.Show(fbMsg, 4.5f, MsrImGuiStyle.StatusErr);
                        }
                    }
                });
        }

        private void SetItemQty(string itemId, int qty)
        {
            if (string.IsNullOrEmpty(itemId)) return;
            if (qty <= 0)
                _cartByItemId.Remove(itemId);
            else
                _cartByItemId[itemId] = qty;
        }

        private void RebuildManifestScratch(string routeId)
        {
            _manifestScratch.Clear();
            foreach (var kv in _cartByItemId)
            {
                if (kv.Value <= 0) continue;
                MsrTradingCatalogItem it = MsrTradingCatalog.FindItem(kv.Key);
                if (it == null || !string.Equals(it.RouteId, routeId, StringComparison.OrdinalIgnoreCase)) continue;
                _manifestScratch.Add(new MsrFreightManifestLine
                {
                    ItemId = it.ItemId,
                    DisplayName = it.DisplayName,
                    OrderedUnits = kv.Value,
                    PricePerUnitCr = MsrTradingCatalog.GetEffectiveUnitPrice(it)
                });
            }
        }

        private static MsrLandingPadSnapshot ResolveSelectedPad(MsrConsoleContext ctx, MsrNetworkSnapshot snap)
        {
            if (snap?.LandingPads == null || snap.LandingPads.Count == 0)
                return null;
            for (int i = 0; i < snap.LandingPads.Count; i++)
            {
                if (snap.LandingPads[i] != null && snap.LandingPads[i].PadCenterRefId == ctx.SelectedTradingPadRefId)
                    return snap.LandingPads[i];
            }
            ctx.SelectedTradingPadRefId = snap.LandingPads[0].PadCenterRefId;
            return snap.LandingPads[0];
        }

        private static string FormatStackBreakdown(MsrTradingCatalogItem item, int qty, int reqStacks)
        {
            if (qty <= 0) return "0 stacks";
            if (item.CargoKind == MsrFreightCargoKind.BulkGas)
                return $"{qty:N0} lot{(qty == 1 ? "" : "s")} ({qty * item.GasMolesPerUnit:N0} mol)";
            if (item.MaxStackSize <= 1)
                return $"{reqStacks} Vending slot{(reqStacks == 1 ? "" : "s")}";
            int full = qty / item.MaxStackSize;
            int rem = qty % item.MaxStackSize;
            if (full > 0 && rem > 0)
                return $"{reqStacks} stack{(reqStacks == 1 ? "" : "s")} ({full}x{item.MaxStackSize} + {rem})";
            if (full > 0)
                return $"{reqStacks} stack{(reqStacks == 1 ? "" : "s")} ({full}x{item.MaxStackSize})";
            return $"1 partial stack ({rem}/{item.MaxStackSize})";
        }

        private static string FormatEta(float seconds)
        {
            int s = Mathf.Max(0, Mathf.CeilToInt(seconds));
            int m = s / 60;
            int r = s % 60;
            return m > 0 ? $"{m}m {r:00}s" : $"{r}s";
        }
    }
}
