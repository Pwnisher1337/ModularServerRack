using System;
using ImGuiNET;
using ModularServerRack.Simulation;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Trading Sub-Tab 2: Visual 3-Track / 8-Route Orbital Supply Progression Tree + Selected Route
    /// Commissioning &amp; Dispatch Gate Inspector (sibling layout to <see cref="MsrResearchTreeView"/>).
    /// Players can run and complete all Qualification Trials directly on their datacenter servers
    /// BEFORE building any Landing Pad; physical Pad/Hangar/Vending/Gas readiness is displayed cleanly
    /// on each node and in the inspector, and enforced only when dispatching cargo shuttles.
    /// </summary>
    internal sealed class MsrTradingCommissioningView
    {
        private readonly struct RouteNodePlacement
        {
            public readonly string RouteId;
            public readonly string ShortTitle;
            public readonly int Row; // 0=Ores & Gas, 1=Clinic & Black-Box, 2=Logistics & Bio
            public readonly int Col; // 0=T1 Entry, 1=T2 Expand, 2=T3 Clearance, 3=Endgame

            public RouteNodePlacement(string routeId, string shortTitle, int row, int col)
            {
                RouteId = routeId;
                ShortTitle = shortTitle;
                Row = row;
                Col = col;
            }
        }

        private static readonly RouteNodePlacement[] GraphNodes =
        {
            // Row 0: Ores & Bulk Gas Tankers
            new RouteNodePlacement("recurso_ores",      "Bulk Raw Ores",    0, 0),
            new RouteNodePlacement("exmin_rare",        "Rare Ores",        0, 1),
            new RouteNodePlacement("sinotai_tankers",   "Gas Tankers",      0, 3),

            // Row 1: Clinic & Hardened L2 Classified
            new RouteNodePlacement("asura_biotech",     "Medical & Bio",    1, 2),
            new RouteNodePlacement("norsec_classified", "Classified Gear",  1, 3),

            // Row 2: Colony Logistics, Seeds & Exotic Cultivars
            new RouteNodePlacement("tksys_logistics",   "Logistics & Kits", 2, 1),
            new RouteNodePlacement("agrizero_seeds",    "Crop Seeds",       2, 2),
            new RouteNodePlacement("agrizero_exotics",  "Exotic Plants",    2, 3),
        };

        private static readonly string[] ColHeaders =
        {
            "T1 · ENTRY",
            "T2 · EXPAND",
            "T3 · CLEARANCE",
            "ENDGAME"
        };

        private static readonly int[] ColHeaderTiers = { 1, 2, 3, 4 };

        private static readonly string[] RowTitles =
        {
            "1. ORES & GAS TANKERS",
            "2. CLINIC & BLACK-BOX",
            "3. LOGISTICS & BIO-CULTIVARS"
        };

        // First populated column for each track row so lane headers sit right above their cards and never cross vertical pipes.
        private static readonly int[] RowFirstCols = { 0, 2, 1 };

        private string _selectedRouteId = string.Empty;

        public void Reset()
        {
            _selectedRouteId = string.Empty;
        }

        public void Draw(MsrConsoleContext ctx, ref MsrTimedBanner feedback, Action<string> onTrialDeployed = null)
        {
            MsrNetworkSnapshot snap = ctx?.Snapshot;
            if (snap == null) return;

            EnsureValidSelection(ctx);
            MsrTradingRouteDef selected = MsrTradingCatalog.FindRoute(_selectedRouteId) ?? MsrTradingCatalog.Routes[0];

            float availW = ImGui.GetContentRegionAvail().x;
            float availH = ImGui.GetContentRegionAvail().y;

            if (availW >= 900f)
            {
                float leftW = Mathf.Floor(availW * 0.625f);

                if (ImGui.BeginChild("##TrCommGraphPane", new Vector2(leftW, 0f), true, ImGuiWindowFlags.HorizontalScrollbar))
                {
                    try
                    {
                        DrawRouteTreeCanvas(ctx, snap, selected);
                    }
                    finally
                    {
                        ImGui.EndChild();
                    }
                }
                else
                {
                    ImGui.EndChild();
                }

                ImGui.SameLine();

                if (ImGui.BeginChild("##TrCommInspectorPane", Vector2.zero, true))
                {
                    try
                    {
                        DrawRouteInspector(ctx, snap, selected, ref feedback, onTrialDeployed);
                    }
                    finally
                    {
                        ImGui.EndChild();
                    }
                }
                else
                {
                    ImGui.EndChild();
                }
            }
            else
            {
                float graphH = Mathf.Clamp(availH * 0.50f, 260f, 440f);
                if (ImGui.BeginChild("##TrCommGraphPane", new Vector2(0f, graphH), true, ImGuiWindowFlags.HorizontalScrollbar))
                {
                    try
                    {
                        DrawRouteTreeCanvas(ctx, snap, selected);
                    }
                    finally
                    {
                        ImGui.EndChild();
                    }
                }
                else
                {
                    ImGui.EndChild();
                }

                ImGui.Spacing();

                if (ImGui.BeginChild("##TrCommInspectorPane", Vector2.zero, true))
                {
                    try
                    {
                        DrawRouteInspector(ctx, snap, selected, ref feedback, onTrialDeployed);
                    }
                    finally
                    {
                        ImGui.EndChild();
                    }
                }
                else
                {
                    ImGui.EndChild();
                }
            }
        }

        private void EnsureValidSelection(MsrConsoleContext ctx)
        {
            if (!string.IsNullOrEmpty(_selectedRouteId) && MsrTradingCatalog.FindRoute(_selectedRouteId) != null)
                return;

            // Priority 1: Active qualification trial
            for (int i = 0; i < MsrTradingCatalog.Routes.Length; i++)
            {
                MsrTradingRouteDef r = MsrTradingCatalog.Routes[i];
                if (!MsrTradingEngine.IsRouteCommissioned(r.RouteId) &&
                    MsrTradingEngine.FindActiveTrialContract(r.RouteId) != null)
                {
                    _selectedRouteId = r.RouteId;
                    return;
                }
            }

            // Priority 2: First unlocked-prereq route ready to qualify
            for (int i = 0; i < MsrTradingCatalog.Routes.Length; i++)
            {
                MsrTradingRouteDef r = MsrTradingCatalog.Routes[i];
                if (!MsrTradingEngine.IsRouteCommissioned(r.RouteId) &&
                    MsrTradingEngine.AreRoutePrereqsMet(r))
                {
                    _selectedRouteId = r.RouteId;
                    return;
                }
            }

            // Priority 3: Sync with catalog selection if valid, else Tier-1 Recurso
            if (!string.IsNullOrEmpty(ctx.SelectedTradingRouteId) &&
                MsrTradingCatalog.FindRoute(ctx.SelectedTradingRouteId) != null)
            {
                _selectedRouteId = ctx.SelectedTradingRouteId;
                return;
            }

            _selectedRouteId = MsrTradingCatalog.Routes[0].RouteId;
        }

        // =====================================================================
        // LEFT PANE: 3-TRACK / 4-COLUMN ORBITAL SUPPLY PROGRESSION TREE
        // =====================================================================
        private void DrawRouteTreeCanvas(MsrConsoleContext ctx, MsrNetworkSnapshot snap, MsrTradingRouteDef selected)
        {
            MsrImGuiWidgets.SectionHeader(
                $"ORBITAL SUPPLY ROUTE TREE ({MsrTradingEngine.CommissionedCount}/{MsrTradingCatalog.Routes.Length})",
                "Trials run on servers · Pads checked only at dispatch",
                MsrImGuiStyle.AccentOrange);
            ImGui.Spacing();

            Vector2 origin = ImGui.GetCursorScreenPos();
            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            float lineH = MsrImGuiWidgets.LineHeight;

            float headerH = Mathf.Ceil(lineH + 10f);
            float laneLblH = Mathf.Ceil(lineH + 4f);
            const float colGap = 20f;
            const float rowGap = 14f;
            const float padSide = 6f;
            const float padBottom = 10f;

            float availW = ImGui.GetContentRegionAvail().x;
            float fitCardW = Mathf.Floor((availW - padSide * 2f - 3f * colGap) / 4f);
            float minCardW = Mathf.Max(
                204f,
                Mathf.Ceil(Mathf.Max(
                    ImGui.CalcTextSize("T3 AGRIZERO").x + ImGui.CalcTextSize("LOCKED").x + 48f,
                    ImGui.CalcTextSize("Med · Hangar · Fridge").x + 28f)));
            float cardW = Mathf.Max(minCardW, Mathf.Min(Mathf.Max(440f, minCardW * 1.4f), fitCardW));
            float cardH = Mathf.Max(104f, Mathf.Ceil(8f + (lineH + 4f) + 6f + lineH + 8f + 5f + 8f + lineH + 8f));
            float rowPitch = laneLblH + cardH + rowGap;

            float gridStartX = origin.x + padSide;
            float gridTopY = origin.y + headerH + 6f;
            float canvasW = padSide * 2f + 4f * cardW + 3f * colGap;
            float canvasH = (gridTopY - origin.y) + 3f * rowPitch - rowGap + padBottom;
            float laneBottomY = gridTopY + 3f * rowPitch - rowGap + 4f;

            // Column header cap bars & subtle vertical tier lanes
            for (int c = 0; c < 4; c++)
            {
                float cx = gridStartX + c * (cardW + colGap);
                Vector4 tCol = MsrImGuiStyle.GetTierVec(ColHeaderTiers[c]);
                dl.AddRectFilled(
                    new Vector2(cx - 4f, origin.y),
                    new Vector2(cx + cardW + 4f, origin.y + headerH),
                    MsrImGuiStyle.WithAlpha(tCol, 0.11f), 5f);
                dl.AddRectFilled(
                    new Vector2(cx - 4f, origin.y + headerH),
                    new Vector2(cx + cardW + 4f, laneBottomY),
                    MsrImGuiStyle.WithAlpha(tCol, 0.030f), 5f);
                float capTextY = origin.y + Mathf.Floor((headerH - lineH) * 0.5f);
                dl.AddText(
                    new Vector2(cx + 6f, capTextY),
                    MsrImGuiStyle.ToU32(tCol),
                    MsrImGuiWidgets.TruncateToWidth(ColHeaders[c], cardW - 10f));
            }

            // Horizontal track lane headers aligned to each track's starting column so pipes never cross text.
            for (int r = 0; r < 3; r++)
            {
                float rowY = gridTopY + r * rowPitch;
                float startX = gridStartX + RowFirstCols[r] * (cardW + colGap);
                Vector4 laneCol = GetTrackAccent(r);
                float lblW = ImGui.CalcTextSize(RowTitles[r]).x;

                dl.AddRectFilled(
                    new Vector2(startX, rowY + 3f),
                    new Vector2(startX + 4f, rowY + lineH - 2f),
                    MsrImGuiStyle.ToU32(laneCol), 2f);
                dl.AddText(
                    new Vector2(startX + 10f, rowY),
                    MsrImGuiStyle.ToU32(laneCol),
                    RowTitles[r]);

                float ruleX0 = startX + 10f + lblW + 10f;
                float ruleX1 = gridStartX + 4f * cardW + 3f * colGap;
                if (ruleX1 > ruleX0 + 12f)
                {
                    float ruleY = rowY + Mathf.Floor(lineH * 0.5f);
                    dl.AddLine(
                        new Vector2(ruleX0, ruleY),
                        new Vector2(ruleX1, ruleY),
                        MsrImGuiStyle.WithAlpha(laneCol, 0.28f), 1f);
                }
            }

            // Pass 1: Orthogonal prerequisite connector pipes UNDER node cards
            for (int i = 0; i < GraphNodes.Length; i++)
            {
                RouteNodePlacement dst = GraphNodes[i];
                MsrTradingRouteDef dstRoute = MsrTradingCatalog.FindRoute(dst.RouteId);
                if (dstRoute == null || string.IsNullOrEmpty(dstRoute.PrereqRouteId)) continue;
                if (!TryFindPlacement(dstRoute.PrereqRouteId, out RouteNodePlacement src)) continue;

                DrawPrereqPipe(dl, gridStartX, gridTopY, laneLblH, cardW, cardH, colGap, rowPitch, src, dst);
            }

            // Pass 2: Interactive Route Node Cards
            for (int i = 0; i < GraphNodes.Length; i++)
            {
                RouteNodePlacement pl = GraphNodes[i];
                MsrTradingRouteDef route = MsrTradingCatalog.FindRoute(pl.RouteId);
                if (route == null) continue;

                Vector2 cardPos = GetCardPos(gridStartX, gridTopY, laneLblH, cardW, colGap, rowPitch, pl.Row, pl.Col);
                bool isSelected = selected != null && string.Equals(selected.RouteId, route.RouteId, StringComparison.OrdinalIgnoreCase);
                DrawRouteNodeCard(dl, snap, route, pl.ShortTitle, cardPos, new Vector2(cardW, cardH), isSelected);
            }

            // Reserve full scrolling canvas bounds for Dear ImGui cleanly
            ImGui.SetCursorScreenPos(new Vector2(origin.x, origin.y + canvasH));
            ImGui.Dummy(new Vector2(canvasW, 2f));
        }

        private static Vector2 GetCardPos(
            float gridStartX, float gridTopY, float laneLblH, float cardW, float colGap, float rowPitch, int row, int col)
        {
            return new Vector2(
                gridStartX + col * (cardW + colGap),
                gridTopY + row * rowPitch + laneLblH);
        }

        private static bool TryFindPlacement(string routeId, out RouteNodePlacement found)
        {
            for (int i = 0; i < GraphNodes.Length; i++)
            {
                if (string.Equals(GraphNodes[i].RouteId, routeId, StringComparison.OrdinalIgnoreCase))
                {
                    found = GraphNodes[i];
                    return true;
                }
            }
            found = default;
            return false;
        }

        private static void DrawPrereqPipe(
            ImDrawListPtr dl,
            float gridStartX, float gridTopY, float laneLblH, float cardW, float cardH, float colGap, float rowPitch,
            RouteNodePlacement src,
            RouteNodePlacement dst)
        {
            bool srcClear = MsrTradingEngine.IsRouteCommissioned(src.RouteId);
            bool dstClear = MsrTradingEngine.IsRouteCommissioned(dst.RouteId);
            bool dstActive = !dstClear && MsrTradingEngine.FindActiveTrialContract(dst.RouteId) != null;

            Vector4 pipeVec = srcClear
                ? (dstClear || dstActive ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.AccentCyan)
                : MsrImGuiStyle.Border;
            float alpha = srcClear ? (dstClear || dstActive ? 0.92f : 0.78f) : 0.55f;
            float thickness = srcClear ? 2.4f : 1.6f;
            uint col = MsrImGuiStyle.WithAlpha(pipeVec, alpha);

            Vector2 sPos = GetCardPos(gridStartX, gridTopY, laneLblH, cardW, colGap, rowPitch, src.Row, src.Col);
            Vector2 dPos = GetCardPos(gridStartX, gridTopY, laneLblH, cardW, colGap, rowPitch, dst.Row, dst.Col);

            if (src.Row == dst.Row && src.Col < dst.Col)
            {
                // Straight horizontal progression (direct or skipping an empty column like ExMin -> Sinotai)
                Vector2 start = new Vector2(sPos.x + cardW, sPos.y + cardH * 0.5f);
                Vector2 end = new Vector2(dPos.x, dPos.y + cardH * 0.5f);
                dl.AddCircleFilled(start, 2.8f, col, 8);
                dl.AddLine(start, end, col, thickness);
                DrawArrowHeadRight(dl, end, col);
                return;
            }

            // Cross-track branch (Recurso -> TK-Xigo, ExMin -> Asura): clean L-drop from parent's bottom center
            Vector2 p0 = new Vector2(sPos.x + cardW * 0.5f, sPos.y + cardH);
            Vector2 p1 = new Vector2(p0.x, dPos.y + cardH * 0.5f);
            Vector2 p2 = new Vector2(dPos.x, p1.y);
            dl.AddCircleFilled(p0, 2.8f, col, 8);
            dl.AddLine(p0, p1, col, thickness);
            dl.AddLine(p1, p2, col, thickness);
            DrawArrowHeadRight(dl, p2, col);
        }

        private static void DrawArrowHeadRight(ImDrawListPtr dl, Vector2 tip, uint col)
        {
            dl.AddTriangleFilled(
                tip,
                new Vector2(tip.x - 6f, tip.y - 3.5f),
                new Vector2(tip.x - 6f, tip.y + 3.5f),
                col);
        }

        private void DrawRouteNodeCard(
            ImDrawListPtr dl,
            MsrNetworkSnapshot snap,
            MsrTradingRouteDef route,
            string shortTitle,
            Vector2 pos,
            Vector2 size,
            bool isSelected)
        {
            ImGui.SetCursorScreenPos(pos);
            bool clicked = ImGui.InvisibleButton($"##TrGraphCard_{route.RouteId}", size);
            bool hovered = ImGui.IsItemHovered();

            if (clicked)
                _selectedRouteId = route.RouteId;

            bool commissioned = MsrTradingEngine.IsRouteCommissioned(route.RouteId);
            bool prereqMet = MsrTradingEngine.AreRoutePrereqsMet(route);
            MsrActiveContract activeTrial = commissioned ? null : MsrTradingEngine.FindActiveTrialContract(route.RouteId);
            bool padReady = HasWiredPadMeetingRoute(snap, route);
            bool isLocked = !commissioned && activeTrial == null && !prereqMet;

            float trialFrac = activeTrial != null ? GetTrialProgressFraction(activeTrial) : (commissioned ? 1f : 0f);

            Vector4 stateAccent = commissioned ? MsrImGuiStyle.StatusOk
                                : activeTrial != null ? MsrImGuiStyle.AccentCyan
                                : prereqMet ? MsrImGuiStyle.GetTierVec(route.Tier)
                                : MsrImGuiStyle.TextMuted;

            string pillTxt = commissioned ? "CLEAR"
                           : activeTrial != null ? $"{trialFrac * 100f:F0}%"
                           : prereqMet ? "READY"
                           : "LOCKED";

            Vector4 bg = isSelected ? MsrImGuiStyle.CardSelectedBg
                       : hovered ? MsrImGuiStyle.CardHoverBg
                       : isLocked ? MsrImGuiStyle.ChildBg
                       : MsrImGuiStyle.CardBg;

            Vector4 brd = isSelected ? MsrImGuiStyle.AccentOrange
                        : activeTrial != null ? MsrImGuiStyle.AccentCyan
                        : commissioned ? MsrImGuiStyle.StatusOk
                        : hovered ? MsrImGuiStyle.AccentCyan
                        : MsrImGuiStyle.BorderSubtle;

            Vector2 max = pos + size;
            if (isSelected)
            {
                dl.AddRect(
                    pos - new Vector2(2f, 2f),
                    max + new Vector2(2f, 2f),
                    MsrImGuiStyle.WithAlpha(MsrImGuiStyle.AccentOrange, 0.35f), 7f, 1.5f);
            }
            dl.AddRectFilled(pos, max, MsrImGuiStyle.ToU32(bg), 6f);
            dl.AddRect(pos, max, MsrImGuiStyle.ToU32(brd), 6f, isSelected || activeTrial != null ? 2.0f : 1.0f);

            // Left status stripe
            dl.AddRectFilled(
                new Vector2(pos.x + 1f, pos.y + 6f),
                new Vector2(pos.x + 5f, max.y - 6f),
                MsrImGuiStyle.ToU32(stateAccent), 2f);

            float x = pos.x + 11f;
            float y = pos.y + 8f;
            float innerW = size.x - 19f;
            float lineH = MsrImGuiWidgets.LineHeight;

            // Row 1: Tier + Faction tag (left) + Status mini-pill (right)
            float pillPadX = 5f;
            float pillW = Mathf.Ceil(ImGui.CalcTextSize(pillTxt).x + pillPadX * 2f);
            float pillH = lineH + 2f;
            Vector2 pillMin = new Vector2(pos.x + size.x - 8f - pillW, y - 1f);
            Vector2 pillMax = new Vector2(pillMin.x + pillW, pillMin.y + pillH);
            dl.AddRectFilled(pillMin, pillMax, MsrImGuiStyle.WithAlpha(stateAccent, isLocked ? 0.14f : 0.22f), 4f);
            dl.AddRect(pillMin, pillMax, MsrImGuiStyle.WithAlpha(stateAccent, isLocked ? 0.45f : 0.78f), 4f, 1f);
            dl.AddText(new Vector2(pillMin.x + pillPadX, y), MsrImGuiStyle.ToU32(isLocked ? MsrImGuiStyle.TextMuted : stateAccent), pillTxt);

            string topLeft = $"T{route.Tier} {route.FactionTag}";
            float leftMaxW = Mathf.Max(40f, innerW - pillW - 5f);
            dl.AddText(
                new Vector2(x, y),
                MsrImGuiStyle.ToU32(isLocked ? MsrImGuiStyle.TextMuted : MsrImGuiStyle.GetTierVec(route.Tier)),
                MsrImGuiWidgets.TruncateToWidth(topLeft, leftMaxW));

            // Row 2: Route Title (Bold when unlocked/selected/ready)
            y += lineH + 7f;
            string fittedTitle = MsrImGuiWidgets.TruncateToWidth(shortTitle, innerW);
            Vector4 titleCol = isLocked ? MsrImGuiStyle.TextSecondary : MsrImGuiStyle.TextPrimary;
            if (!isLocked && MsrImGuiFonts.TryGetFont(MsrFontKind.Bold, fittedTitle, out ImFontPtr boldFont, out float boldPx))
                dl.AddText(boldFont, boldPx, new Vector2(x, y), MsrImGuiStyle.ToU32(titleCol), fittedTitle);
            else
                dl.AddText(new Vector2(x, y), MsrImGuiStyle.ToU32(titleCol), fittedTitle);

            // Row 3: Slim Progress / State Track Bar
            y += lineH + 8f;
            const float barH = 5f;
            Vector2 barA = new Vector2(x, y);
            Vector2 barB = new Vector2(x + innerW, y + barH);
            dl.AddRectFilled(barA, barB, MsrImGuiStyle.WithAlpha(MsrImGuiStyle.Border, 0.35f), 2.5f);
            if (trialFrac > 0.001f)
            {
                float fillW = Mathf.Max(5f, innerW * Mathf.Clamp01(trialFrac));
                dl.AddRectFilled(barA, new Vector2(x + fillW, y + barH), MsrImGuiStyle.ToU32(stateAccent), 2.5f);
            }
            else if (prereqMet)
            {
                dl.AddRectFilled(barA, new Vector2(x + 18f, y + barH), MsrImGuiStyle.WithAlpha(stateAccent, 0.45f), 2.5f);
            }

            // Row 4: Dispatch Gate / Pad Readiness summary
            y += barH + 8f;
            string footTxt;
            Vector4 footCol;
            if (activeTrial != null)
            {
                footTxt = activeTrial.Mode == MsrWorkloadMode.BatchJob
                    ? $"Trial · {MsrConsoleFormatters.FormatTimeShort(activeTrial.BatchDeadlineRemainingSec)} left"
                    : $"SLA {activeTrial.SlaHealth:F0}% · {MsrCalendarAndMarketMath.FormatDaysShort(activeTrial.TermRemainingSeconds)}";
                footCol = MsrImGuiStyle.AccentCyan;
            }
            else if (commissioned && padReady)
            {
                footTxt = $"Pad Ready ({FormatPadSizeShort(route.MinPadSize)})";
                footCol = MsrImGuiStyle.StatusOk;
            }
            else
            {
                footTxt = FormatCompactDispatchGate(route);
                footCol = padReady ? MsrImGuiStyle.StatusOk : (isLocked ? MsrImGuiStyle.TextMuted : MsrImGuiStyle.TextSecondary);
            }
            dl.AddText(new Vector2(x, y), MsrImGuiStyle.ToU32(footCol), MsrImGuiWidgets.TruncateToWidth(footTxt, innerW));

            if (hovered)
            {
                MsrImGuiWidgets.SetHoverHint(
                    $"{route.FactionName} — {route.RouteTitle}: {route.UnlockSummary}",
                    commissioned || activeTrial != null ? MsrHintTone.Metric : MsrHintTone.Info,
                    $"T{route.Tier}");
            }
        }

        // =====================================================================
        // RIGHT PANE: SELECTED ROUTE COMMISSIONING & LOGISTICS INSPECTOR
        // =====================================================================
        private void DrawRouteInspector(
            MsrConsoleContext ctx,
            MsrNetworkSnapshot snap,
            MsrTradingRouteDef route,
            ref MsrTimedBanner feedback,
            Action<string> onTrialDeployed)
        {
            if (route == null) return;

            bool commissioned = MsrTradingEngine.IsRouteCommissioned(route.RouteId);
            bool prereqMet = MsrTradingEngine.AreRoutePrereqsMet(route);
            MsrActiveContract activeTrial = commissioned ? null : MsrTradingEngine.FindActiveTrialContract(route.RouteId);
            bool padReady = HasWiredPadMeetingRoute(snap, route);
            bool isCreative = MsrUiRuntime.IsCreative;

            string statusTxt = commissioned ? "COMMISSIONED"
                             : activeTrial != null ? "IN TRIAL"
                             : prereqMet ? "READY"
                             : "LOCKED";
            MsrTone statusTone = commissioned ? MsrTone.Ok
                               : activeTrial != null ? MsrTone.Info
                               : prereqMet ? MsrTone.Brand
                               : MsrTone.Neutral;

            // Header: Route title + smooth status pill
            MsrKit.EntityTitle($"{route.FactionName} — {route.RouteTitle}", statusTxt, statusTone);

            // Compact tag strip: Tier, Faction, Operation name
            string opName = route.TrialTitle;
            int dashIdx = opName.IndexOf("—", StringComparison.Ordinal);
            if (dashIdx >= 0 && dashIdx + 1 < opName.Length)
                opName = opName.Substring(dashIdx + 1).Trim();

            MsrKit.BeginTagRow();
            MsrKit.RowTag($"T{route.Tier}", MsrImGuiStyle.GetTierVec(route.Tier));
            MsrKit.RowTag(route.FactionTag, statusTone);
            MsrKit.RowTag($"Op: {opName}", MsrTone.Neutral);
            MsrKit.EndTagRow();

            ImGui.Spacing();

            // Concise mission brief
            float wrapW = Mathf.Max(180f, ImGui.GetContentRegionAvail().x - 4f);
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + wrapW);
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, route.LoreBrief);
            ImGui.PopTextWrapPos();
            ImGui.Spacing();

            // Permanent Unlock callout
            MsrKit.Callout(
                $"TrUnlock_{route.RouteId}",
                commissioned ? MsrTone.Ok : MsrTone.Info,
                "Permanent Supply Unlock",
                route.UnlockSummary);

            ImGui.Spacing();

            // Primary Action / Active Trial Panel (mirroring Research's Action box right near the top!)
            MsrTimedBanner localFb = feedback;
            DrawInspectorActionBox(ctx, route, commissioned, prereqMet, activeTrial, isCreative, ref localFb, onTrialDeployed);
            feedback = localFb;

            ImGui.Spacing();

            // Section 1: Qualification Trial (Server Workload · No Pad Needed)
            MsrKit.SectionLabel("1. QUALIFICATION TRIAL", "No pad needed");
            if (MsrKit.BeginProps($"##TrTrialProps_{route.RouteId}", pairs: 1))
            {
                string modeTxt = route.TrialMode == MsrWorkloadMode.BatchJob
                    ? $"Batch ({route.BatchWorkUnits:F0} WU · {MsrConsoleFormatters.FormatTimeShort(route.BatchDeadlineSec)} limit)"
                    : $"Continuous SLA ({route.SlaTermDays} Contract Day{(route.SlaTermDays == 1 ? "" : "s")})";
                string gpuTxt = route.VmGpuCores > 0 ? $" · {route.VmGpuCores * route.TrialVmCount} vGPU" : string.Empty;
                string fleetTxt = $"{route.TrialVmCount} VMs · {route.VmCpuCores * route.TrialVmCount} vCPU · {MsrHardwareSpecs.FormatCapacityGb(route.VmRamGb * route.TrialVmCount)}{gpuTxt}";
                string sanTxt = $"{MsrHardwareSpecs.FormatStorageTb(route.VmStorageTb * route.TrialVmCount + route.ExtraStorageTb)} · WAN T{route.MinWanTier}+";
                string secTxt = route.RequiresBlackBoxL2 ? "Hardened L2 (PIN + No WiFi)"
                              : route.RequiresPinFirewall ? "L1 PIN Firewall"
                              : "Standard WAN";
                if (route.StrictZeroThrottle)
                    secTxt += " · Zero-Throttle";

                MsrKit.Prop("Workload", modeTxt);
                MsrKit.Prop("VM Fleet", fleetTxt);
                MsrKit.Prop("SAN & WAN", sanTxt);
                MsrKit.Prop("Security", secTxt, route.RequiresBlackBoxL2 ? MsrTone.Danger : (route.RequiresPinFirewall ? MsrTone.Warn : MsrTone.Neutral));
                MsrKit.Prop("Reward", $"Permanent Clearance + {route.ReputationReward} Rep XP", MsrTone.Ok, "Aborting a Qualification Trial carries zero reputation or credit penalty.");
                MsrKit.EndProps();
            }

            ImGui.Spacing();

            // Section 2: Physical Logistics Gate (Checked at Shuttle Dispatch Only)
            MsrKit.SectionLabel("2. SHUTTLE DISPATCH GATE", "Checked at dispatch");
            if (MsrKit.BeginProps($"##TrGateProps_{route.RouteId}", pairs: 1))
            {
                string padTxt = MsrTradingCatalog.FormatPadSize(route.MinPadSize) + " min";
                if (route.RequiresL2SecurityForDispatch)
                    padTxt += " · Hardened L2 Site";
                string recTxt = route.IsGasTankerRoute ? "Landing Pad Gas Pump / Tank Connector"
                              : route.RequiresRefrigeratedVending ? "Powered Refrigerated Vending Machine"
                              : "Powered Vending Machine (100 slots)";
                string atmTxt = route.RequiresBreathableHangar
                    ? "Pressurized Breathable Hangar (20–200 kPa O2)"
                    : "Vacuum / Outdoor Pad OK";

                MsrKit.Prop("Landing Pad", padTxt);
                MsrKit.Prop("Receiver", recTxt);
                MsrKit.Prop("Atmosphere", atmTxt, route.RequiresBreathableHangar ? MsrTone.Info : MsrTone.Neutral);
                MsrKit.Prop(
                    "Site Status",
                    padReady ? "Matching wired pad READY now" : "Build later — does not block trial",
                    padReady ? MsrTone.Ok : MsrTone.Neutral);
                MsrKit.EndProps();
            }
        }

        private void DrawInspectorActionBox(
            MsrConsoleContext ctx,
            MsrTradingRouteDef route,
            bool commissioned,
            bool prereqMet,
            MsrActiveContract activeTrial,
            bool isCreative,
            ref MsrTimedBanner feedback,
            Action<string> onTrialDeployed)
        {
            MsrTimedBanner localFb = feedback;

            if (commissioned)
            {
                MsrImGuiWidgets.FramedCard(
                    $"TrActComm_{route.RouteId}",
                    MsrImGuiStyle.ChildBg,
                    MsrImGuiStyle.StatusOk,
                    MsrImGuiStyle.StatusOk,
                    3f,
                    _ =>
                    {
                        if (MsrImGuiWidgets.Button($"Open {route.FactionName} Catalog ->##OpenCat_{route.RouteId}", MsrImGuiStyle.ToneOrange))
                        {
                            ctx.SelectedTradingRouteId = route.RouteId;
                            ctx.TradingSubTab = MsrTradingSubTab.SupplyCatalog;
                        }
                        if (isCreative)
                        {
                            ImGui.SameLine(0f, 8f);
                            if (ctx.ControlButton($"[Creative] Revoke##Rev_{route.RouteId}", MsrImGuiStyle.ToneDark))
                            {
                                ctx.Motherboard?.SendCreativeSetRouteCommissioned(route.RouteId, false);
                                localFb.Show($"Revoked '{route.RouteTitle}'.", 3.0f, MsrImGuiStyle.StatusWarn);
                                ctx.RequestRefresh();
                            }
                        }
                    });
            }
            else if (activeTrial != null)
            {
                float frac = GetTrialProgressFraction(activeTrial);
                string phaseLbl = activeTrial.Phase == MsrContractPhase.Downloading ? "Downloading Workload"
                                : activeTrial.Phase == MsrContractPhase.Uploading ? "Uploading Certification"
                                : activeTrial.Mode == MsrWorkloadMode.BatchJob ? "Batch Qualification"
                                : $"SLA Health {activeTrial.SlaHealth:F0}%";
                string valTxt = activeTrial.Phase == MsrContractPhase.Downloading || activeTrial.Phase == MsrContractPhase.Uploading
                    ? $"{frac * 100f:F0}%"
                    : activeTrial.Mode == MsrWorkloadMode.BatchJob
                        ? $"{frac * 100f:F0}% · {MsrConsoleFormatters.FormatTimeShort(activeTrial.BatchDeadlineRemainingSec)} left"
                        : $"{frac * 100f:F0}% · {MsrCalendarAndMarketMath.FormatDaysShort(activeTrial.TermRemainingSeconds)} left";

                MsrImGuiWidgets.FramedCard(
                    $"TrActLive_{route.RouteId}",
                    MsrImGuiStyle.ChildBg,
                    MsrImGuiStyle.AccentCyan,
                    MsrImGuiStyle.AccentCyan,
                    3f,
                    _ =>
                    {
                        MsrKit.Meter(phaseLbl, frac, valTxt, MsrTone.Info);
                        ImGui.Spacing();
                        if (MsrImGuiWidgets.Button($"Inspect Active VMs ->##JmpTr_{route.RouteId}", MsrImGuiStyle.TonePrimary))
                        {
                            ctx.SelectedContractId = activeTrial.ContractId;
                            ctx.OpenContracts(MsrContractsSubTab.Active);
                        }
                        ImGui.SameLine(0f, 8f);
                        if (ctx.ControlButton($"Abort Trial##AbtTr_{route.RouteId}", MsrImGuiStyle.ToneDanger))
                        {
                            ctx.Motherboard?.SendCancelContract(activeTrial.ContractId, forceImmediate: true);
                            localFb.Show($"Aborted Qualification Trial '{route.TrialTitle}' (no penalty).", 4.0f, MsrImGuiStyle.StatusWarn);
                            ctx.RequestRefresh();
                        }
                    });
            }
            else if (!prereqMet)
            {
                MsrTradingRouteDef pre = MsrTradingCatalog.FindRoute(route.PrereqRouteId);
                string preName = pre != null ? $"{pre.FactionName} — {pre.RouteTitle}" : route.PrereqRouteId;

                MsrImGuiWidgets.FramedCard(
                    $"TrActLock_{route.RouteId}",
                    MsrImGuiStyle.ChildBg,
                    MsrImGuiStyle.Border,
                    MsrImGuiStyle.StatusWarn,
                    3f,
                    _ =>
                    {
                        MsrImGuiWidgets.TextColored(MsrImGuiStyle.StatusWarn, $"Requires: {preName}");
                        ImGui.Spacing();
                        if (pre != null && MsrImGuiWidgets.Button($"Select {pre.FactionName} ->##SelPre_{route.RouteId}", MsrImGuiStyle.ToneDark))
                            _selectedRouteId = pre.RouteId;

                        if (isCreative)
                        {
                            if (pre != null) ImGui.SameLine(0f, 8f);
                            if (ctx.ControlButton($"[Creative] Unlock##UnlPr_{route.RouteId}", MsrImGuiStyle.ToneDark))
                            {
                                ctx.Motherboard?.SendCreativeSetRouteCommissioned(route.RouteId, true);
                                localFb.Show($"Commissioned '{route.RouteTitle}' (Creative).", 3.0f, MsrImGuiStyle.AccentCyan);
                                ctx.RequestRefresh();
                            }
                        }
                    });
            }
            else
            {
                MsrImGuiWidgets.FramedCard(
                    $"TrActReady_{route.RouteId}",
                    MsrImGuiStyle.ChildBg,
                    MsrImGuiStyle.AccentOrange,
                    MsrImGuiStyle.AccentOrange,
                    3f,
                    _ =>
                    {
                        if (ctx.ControlButton($"Start Qualification Trial ->##StartTr_{route.RouteId}", MsrImGuiStyle.ToneOrange))
                        {
                            MsrContractOffer trialOffer = MsrTradingCatalog.BuildClearanceTrialOffer(route);
                            ctx.ContractDeployPopup.Open(trialOffer, onDeployed: msg =>
                            {
                                onTrialDeployed?.Invoke(msg);
                            });
                        }
                        if (isCreative)
                        {
                            ImGui.SameLine(0f, 8f);
                            if (ctx.ControlButton($"[Creative] Unlock##UnlCr_{route.RouteId}", MsrImGuiStyle.ToneDark))
                            {
                                ctx.Motherboard?.SendCreativeSetRouteCommissioned(route.RouteId, true);
                                localFb.Show($"Commissioned '{route.RouteTitle}' (Creative).", 3.0f, MsrImGuiStyle.AccentCyan);
                                ctx.RequestRefresh();
                            }
                        }
                        MsrKit.Hint("Opens the Cluster & VLAN placement workbench (abort anytime penalty-free).");
                    });
            }

            feedback = localFb;
        }

        private static Vector4 GetTrackAccent(int row)
        {
            switch (row)
            {
                case 0: return MsrImGuiStyle.AccentOrange;
                case 1: return MsrImGuiStyle.AccentCyan;
                default: return MsrImGuiStyle.StatusOk;
            }
        }

        private static float GetTrialProgressFraction(MsrActiveContract trial)
        {
            if (trial == null) return 0f;
            if (trial.Phase == MsrContractPhase.Downloading || trial.Phase == MsrContractPhase.Uploading)
                return trial.TransferFraction;
            return trial.Mode == MsrWorkloadMode.BatchJob ? trial.BatchFraction : trial.TermFraction;
        }

        private static string FormatPadSizeShort(MsrPadSizeTier size)
        {
            switch (size)
            {
                case MsrPadSizeTier.Small:  return "Small";
                case MsrPadSizeTier.Medium: return "Med";
                case MsrPadSizeTier.Large:  return "Large";
                default:                    return "Any";
            }
        }

        private static string FormatCompactDispatchGate(MsrTradingRouteDef route)
        {
            string pad = FormatPadSizeShort(route.MinPadSize);
            if (route.IsGasTankerRoute)            return $"{pad} · Gas Pipe";
            if (route.RequiresL2SecurityForDispatch) return $"{pad} · L2 Site";
            if (route.RequiresBreathableHangar && route.RequiresRefrigeratedVending) return $"{pad} · Air + Cold";
            if (route.RequiresBreathableHangar)    return $"{pad} · Breathable";
            return $"{pad} · Outdoor";
        }

        private static bool HasWiredPadMeetingRoute(MsrNetworkSnapshot snap, MsrTradingRouteDef route)
        {
            if (snap?.LandingPads == null || route == null) return false;
            for (int i = 0; i < snap.LandingPads.Count; i++)
            {
                MsrLandingPadSnapshot p = snap.LandingPads[i];
                if (p == null || !p.IsOperational) continue;
                if (p.MaxPadSize < route.MinPadSize) continue;
                if (route.RequiresBreathableHangar && !p.IsBreathableHangar) continue;
                if (route.IsGasTankerRoute)
                {
                    if (!p.HasGasConnector) continue;
                }
                else
                {
                    if (route.RequiresRefrigeratedVending && p.RefrigeratedVendingCount <= 0) continue;
                    if (!route.RequiresRefrigeratedVending && p.TotalVendingCount <= 0) continue;
                }
                return true;
            }
            return false;
        }
    }
}
