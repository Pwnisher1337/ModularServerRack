using System;
using System.Collections.Generic;
using ImGuiNET;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Navigation components, one visual style per level so the eye can tell them apart:
    /// <list type="number">
    /// <item><b>Main tabs</b> (<see cref="TabItem"/>): connected top-rounded folder tabs on a recessed rail;
    /// the active tab rises with Bold text, an orange top accent bar, and opens directly into the view below.</item>
    /// <item><b>Sub-tabs</b> (<see cref="SubTabsBegin"/> / <see cref="SubTab"/> / <see cref="SubTabsEnd"/>):
    /// a segmented control, the selected segment raised in steel blue.</item>
    /// <item><b>Filters &amp; view toggles</b> (<see cref="FilterChip"/>): small outlined chips, selected = Info tint.</item>
    /// </list>
    /// Labels keep the existing convention, and the trailing count is pulled out and drawn as a badge:
    /// <c>"Name (12)"</c> = muted count, <c>"Name (!2)"</c> = red alert badge, <c>"Name (8) [!3]"</c> = both.
    /// Anything after <c>##</c> is the ImGui id suffix and is not shown.
    /// </summary>
    internal static class MsrNav
    {
        private readonly struct ParsedLabel
        {
            public readonly string Name;
            public readonly string Count;
            public readonly string Alert;

            public ParsedLabel(string name, string count, string alert)
            {
                Name = name;
                Count = count;
                Alert = alert;
            }
        }

        // Labels are usually rebuilt every frame with the same text; parse once per distinct text.
        private static readonly Dictionary<string, ParsedLabel> _parseCache = new Dictionary<string, ParsedLabel>(128, StringComparer.Ordinal);
        private static readonly Dictionary<string, string> _visibleCache = new Dictionary<string, string>(64, StringComparer.Ordinal);

        // Sub-tab group container widths, measured on the previous frame (keyed by ImGui id).
        private static readonly Dictionary<uint, float> _groupWidths = new Dictionary<uint, float>(32);
        private static uint _groupId;
        private static Vector2 _groupStart;
        private static float _groupMaxX;
        private static bool _groupOpen;

        // Main tab row
        private static Vector2 _tabRowStart;
        private static float _tabRowEndX;
        private static float _tabRowHeight;
        private static bool _hasActiveTab;
        private static float _activeTabX0;
        private static float _activeTabX1;

        private static readonly Vector4 TabWellBg       = new Vector4(0.044f, 0.050f, 0.060f, 1.00f);
        private static readonly Vector4 TabInactiveBg   = new Vector4(0.068f, 0.078f, 0.092f, 1.00f);
        private static readonly Vector4 TabHoverBg      = new Vector4(0.096f, 0.110f, 0.132f, 1.00f);
        private static readonly Vector4 TabActiveTopBg  = new Vector4(0.118f, 0.136f, 0.162f, 1.00f);
        private static readonly Vector4 TabActiveBotBg  = new Vector4(0.075f, 0.084f, 0.098f, 1.00f); // matches WindowBg seamlessly
        private static readonly Vector4 TabActiveBorder = new Vector4(0.265f, 0.308f, 0.368f, 0.96f);
        private static readonly Vector4 TabRailBorder   = new Vector4(0.220f, 0.258f, 0.310f, 0.90f);

        private const float BadgeGap = 6f;

        // =====================================================================
        // LABEL PARSING
        // =====================================================================
        private static ParsedLabel Parse(string label)
        {
            if (string.IsNullOrEmpty(label)) return new ParsedLabel(string.Empty, null, null);
            if (_parseCache.TryGetValue(label, out ParsedLabel cached)) return cached;
            if (_parseCache.Count > 512) _parseCache.Clear();

            string visible = label;
            int hash = visible.IndexOf("##", StringComparison.Ordinal);
            if (hash >= 0) visible = visible.Substring(0, hash);
            visible = visible.TrimEnd();

            string count = null;
            string alert = null;

            // Optional trailing "[...]" (used for alert counts next to a total)
            if (visible.EndsWith("]", StringComparison.Ordinal))
            {
                int open = visible.LastIndexOf('[');
                if (open > 0)
                {
                    TakeBadge(visible.Substring(open + 1, visible.Length - open - 2).Trim(), ref count, ref alert);
                    visible = visible.Substring(0, open).TrimEnd();
                }
            }

            // Optional trailing "(...)"
            if (visible.EndsWith(")", StringComparison.Ordinal))
            {
                int open = visible.LastIndexOf('(');
                if (open > 0)
                {
                    TakeBadge(visible.Substring(open + 1, visible.Length - open - 2).Trim(), ref count, ref alert);
                    visible = visible.Substring(0, open).TrimEnd();
                }
            }

            var parsed = new ParsedLabel(visible, count, alert);
            _parseCache[label] = parsed;
            return parsed;
        }

        private static void TakeBadge(string inner, ref string count, ref string alert)
        {
            if (string.IsNullOrEmpty(inner)) return;
            if (inner[0] == '!')
            {
                string a = inner.Substring(1).Trim();
                if (alert == null) alert = a.Length > 0 ? a : "!";
            }
            else if (count == null)
            {
                count = inner;
            }
        }

        private static float MeasureBadges(in ParsedLabel p)
        {
            float w = 0f;
            if (p.Count != null) w += BadgeGap + ImGui.CalcTextSize(p.Count).x;
            if (p.Alert != null) w += BadgeGap + ImGui.CalcTextSize(p.Alert).x + 10f;
            return w;
        }

        /// <summary>Draws count (muted) then alert pill (red) starting at x; returns end x.</summary>
        private static float DrawBadges(ImDrawListPtr dl, in ParsedLabel p, float x, float textY, Vector4 countColor)
        {
            float lineH = MsrImGuiWidgets.LineHeight;
            if (p.Count != null)
            {
                x += BadgeGap;
                dl.AddText(new Vector2(x, textY), MsrImGuiStyle.ToU32(countColor), p.Count);
                x += ImGui.CalcTextSize(p.Count).x;
            }
            if (p.Alert != null)
            {
                x += BadgeGap;
                float aw = ImGui.CalcTextSize(p.Alert).x + 10f;
                Vector2 a0 = new Vector2(x, textY - 1f);
                Vector2 a1 = new Vector2(x + aw, textY + lineH + 1f);
                dl.AddRectFilled(a0, a1, MsrImGuiStyle.WithAlpha(MsrImGuiStyle.StatusErr, 0.88f), lineH * 0.5f);
                dl.AddText(new Vector2(x + 5f, textY), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), p.Alert);
                x += aw;
            }
            return x;
        }

        /// <summary>Full visible label (name + badges) without ImGui '##' id suffix (cached, 0 B/frame).</summary>
        private static string VisibleLabel(string label)
        {
            if (string.IsNullOrEmpty(label)) return string.Empty;
            if (_visibleCache.TryGetValue(label, out string cached)) return cached;
            if (_visibleCache.Count > 512) _visibleCache.Clear();
            int hash = label.IndexOf("##", StringComparison.Ordinal);
            string vis = hash >= 0 ? label.Substring(0, hash) : label;
            _visibleCache[label] = vis;
            return vis;
        }

        // =====================================================================
        // LEVEL 1: MAIN TABS (connected top-rounded folder tabs)
        // =====================================================================

        /// <summary>Starts a main tab row at the cursor. Call <see cref="TabRowEnd"/> after the row (and any right-side buttons).</summary>
        public static void TabRowBegin()
        {
            _tabRowStart = ImGui.GetCursorScreenPos();
            _tabRowEndX = _tabRowStart.x + Mathf.Max(60f, ImGui.GetContentRegionAvail().x);
            _tabRowHeight = TabHeight;
            _hasActiveTab = false;
            _activeTabX0 = 0f;
            _activeTabX1 = 0f;

            // Subtle darker recessed tab rail behind the whole strip so folder tabs pop from the view body below.
            float baselineY = _tabRowStart.y + _tabRowHeight - 1f;
            ImGui.GetWindowDrawList().AddRectFilled(
                new Vector2(_tabRowStart.x - 4f, _tabRowStart.y - 3f),
                new Vector2(_tabRowEndX + 4f, baselineY),
                MsrImGuiStyle.ToU32(TabWellBg),
                MsrImGuiStyle.RadiusSm,
                ImDrawFlags.RoundCornersTop);
        }

        public static float TabHeight
        {
            get
            {
                float headingPx = MsrImGuiFonts.HasNativeFonts ? MsrImGuiFonts.HeadingSizePx : MsrImGuiWidgets.LineHeight;
                return Mathf.Ceil(Mathf.Max(MsrImGuiWidgets.FrameHeight + 8f, headingPx + 16f));
            }
        }

        public static bool TabItem(string label, bool active)
        {
            ParsedLabel p = Parse(label);
            float lineH = MsrImGuiWidgets.LineHeight;
            float padX = MsrImGuiStyle.Space3 + 1f;
            float h = TabHeight;

            // Use crisp native 1.15x (28 px) baked fonts for Main Tabs: HeadingRegular when inactive,
            // Heading (Bold) when active — identical monospace advance width so tabs never shift on click.
            MsrFontKind tabFontKind = active ? MsrFontKind.Heading : MsrFontKind.HeadingRegular;
            ImFontPtr tabFont = default;
            float tabFontPx = 0f;
            bool useNativeTabFont = MsrImGuiFonts.TryGetFont(tabFontKind, p.Name, out tabFont, out tabFontPx);
            Vector2 nameSize = useNativeTabFont
                ? MsrImGuiFonts.MeasureWithFont(tabFont, tabFontPx, p.Name)
                : new Vector2(ImGui.CalcTextSize(p.Name).x, lineH);
            float nameW = nameSize.x;
            float w = Mathf.Ceil(padX * 2f + nameW + MeasureBadges(p));

            Vector2 pos = ImGui.GetCursorScreenPos();
            bool clicked = ImGui.InvisibleButton(label, new Vector2(w, h));
            bool hovered = ImGui.IsItemHovered();

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            float r = MsrImGuiStyle.RadiusMd;
            float baselineY = _tabRowStart.y + _tabRowHeight - 1f;
            float x0 = pos.x;
            float x1 = pos.x + w;

            if (active)
            {
                _hasActiveTab = true;
                _activeTabX0 = x0;
                _activeTabX1 = x1;

                // Elevated folder tab that opens directly into the view below (no bottom border; smoothly fades into WindowBg).
                float y0 = pos.y;
                float yBot = baselineY + 1f;
                uint topCol = MsrImGuiStyle.ToU32(TabActiveTopBg);
                uint botCol = MsrImGuiStyle.ToU32(TabActiveBotBg);

                dl.AddRectFilled(new Vector2(x0, y0), new Vector2(x1, y0 + r + 2f), topCol, r, ImDrawFlags.RoundCornersTop);
                dl.AddRectFilledMultiColor(new Vector2(x0, y0 + r), new Vector2(x1, yBot), topCol, topCol, botCol, botCol);

                // Crisp 3 px Brand orange top cap following the exact top-rounded corners.
                dl.PushClipRect(new Vector2(x0, y0), new Vector2(x1, y0 + 3f), true);
                dl.AddRectFilled(new Vector2(x0, y0), new Vector2(x1, y0 + 10f), MsrImGuiStyle.ToU32(MsrImGuiStyle.AccentOrange), r, ImDrawFlags.RoundCornersTop);
                dl.PopClipRect();

                // Left + top + right contour clipped flush at the baseline so the bottom stays completely open into the view.
                dl.PushClipRect(new Vector2(x0 - 1f, y0 - 1f), new Vector2(x1 + 1f, baselineY + 1f), true);
                dl.AddRect(new Vector2(x0, y0), new Vector2(x1, baselineY + 6f), MsrImGuiStyle.ToU32(TabActiveBorder), r, ImDrawFlags.RoundCornersTop, 1f);
                dl.PopClipRect();
            }
            else
            {
                // Recessed folder tab sitting on the baseline, 2 px shorter than the active tab.
                float y0 = pos.y + 2f;
                uint bgCol = MsrImGuiStyle.ToU32(hovered ? TabHoverBg : TabInactiveBg);
                uint bdrCol = MsrImGuiStyle.ToU32(hovered ? MsrImGuiStyle.Border : MsrImGuiStyle.BorderSubtle);

                dl.AddRectFilled(new Vector2(x0, y0), new Vector2(x1, baselineY), bgCol, r, ImDrawFlags.RoundCornersTop);
                dl.PushClipRect(new Vector2(x0 - 1f, y0 - 1f), new Vector2(x1 + 1f, baselineY), true);
                dl.AddRect(new Vector2(x0, y0), new Vector2(x1, baselineY + 6f), bdrCol, r, ImDrawFlags.RoundCornersTop, 1f);
                dl.PopClipRect();
            }

            // Keep text & badges centered on one steady horizontal midline across active & inactive tabs.
            Vector4 txt = active || hovered ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.TextSecondary;
            float midTop = pos.y + 2f;
            float midSpan = h - 3f;
            float textY = midTop + Mathf.Floor((midSpan - nameSize.y) * 0.5f);
            float badgeY = midTop + Mathf.Floor((midSpan - lineH) * 0.5f);
            if (useNativeTabFont)
                dl.AddText(tabFont, tabFontPx, new Vector2(x0 + padX, textY), MsrImGuiStyle.ToU32(txt), p.Name);
            else
                dl.AddText(new Vector2(x0 + padX, textY), MsrImGuiStyle.ToU32(txt), p.Name);

            DrawBadges(dl, p, x0 + padX + nameW, badgeY, active ? MsrImGuiStyle.TextSecondary : MsrImGuiStyle.TextMuted);

            return clicked;
        }

        /// <summary>
        /// Moves the cursor so a right-side button row of <paramref name="buttonsWidth"/> lines up with the tab text.
        /// Call after <c>ImGui.SameLine()</c>.
        /// </summary>
        public static void AlignTabRowButtons(float buttonsWidth)
        {
            MsrImGuiWidgets.AlignRight(buttonsWidth);
            float dy = Mathf.Floor((_tabRowHeight - MsrImGuiWidgets.FrameHeight) * 0.5f);
            if (dy > 0f) ImGui.SetCursorScreenPos(new Vector2(ImGui.GetCursorScreenPos().x, _tabRowStart.y + dy));
        }

        /// <summary>
        /// <c>SameLine</c> for buttons placed via <see cref="AlignTabRowButtons"/>: keeps them on the same
        /// vertical offset (plain SameLine would snap back to the row top).
        /// </summary>
        public static void SameLineInTabRow(float spacing)
        {
            float y = ImGui.GetItemRectMin().y;
            ImGui.SameLine(0f, spacing);
            ImGui.SetCursorScreenPos(new Vector2(ImGui.GetCursorScreenPos().x, y));
        }

        /// <summary>Draws the row's full-width baseline (broken cleanly under the active tab so it connects into the view) and moves below the row.</summary>
        public static void TabRowEnd()
        {
            float leftX = _tabRowStart.x - 4f;
            float rightX = _tabRowEndX + 4f;
            float y = _tabRowStart.y + _tabRowHeight - 1f;
            uint railCol = MsrImGuiStyle.ToU32(TabRailBorder);
            ImDrawListPtr dl = ImGui.GetWindowDrawList();

            if (_hasActiveTab)
            {
                if (_activeTabX0 > leftX)
                    dl.AddLine(new Vector2(leftX, y), new Vector2(_activeTabX0 + 1f, y), railCol, 1f);
                if (rightX > _activeTabX1)
                    dl.AddLine(new Vector2(_activeTabX1 - 1f, y), new Vector2(rightX, y), railCol, 1f);
            }
            else
            {
                dl.AddLine(new Vector2(leftX, y), new Vector2(rightX, y), railCol, 1f);
            }

            ImGui.SetCursorScreenPos(new Vector2(_tabRowStart.x, _tabRowStart.y + _tabRowHeight + MsrImGuiStyle.Space2));
            ImGui.Dummy(Vector2.zero);
        }

        // =====================================================================
        // LEVEL 2: SUB-TABS (segmented control)
        // =====================================================================

        /// <summary>
        /// Opens a segmented sub-tab group. Use <c>ImGui.SameLine()</c> between <see cref="SubTab"/> calls as before;
        /// item spacing is tightened inside the group. Always pair with <see cref="SubTabsEnd"/>.
        /// </summary>
        public static void SubTabsBegin(string id)
        {
            if (_groupOpen) SubTabsEnd(); // defensive: never leave the style var pushed

            _groupId = ImGui.GetID(id);
            _groupStart = ImGui.GetCursorScreenPos();
            _groupMaxX = _groupStart.x;
            _groupOpen = true;

            float h = MsrImGuiWidgets.FrameHeight;
            if (_groupWidths.TryGetValue(_groupId, out float w) && w > 0f)
            {
                ImDrawListPtr dl = ImGui.GetWindowDrawList();
                Vector2 a = _groupStart - new Vector2(2f, 2f);
                Vector2 b = _groupStart + new Vector2(w + 2f, h + 2f);
                dl.AddRectFilled(a, b, MsrImGuiStyle.ToU32(MsrImGuiStyle.ChildBg), MsrImGuiStyle.RadiusMd + 1f);
                dl.AddRect(a, b, MsrImGuiStyle.ToU32(MsrImGuiStyle.BorderSubtle), MsrImGuiStyle.RadiusMd + 1f, 1f);
            }

            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(2f, MsrImGuiStyle.ItemSpacing.y));
        }

        public static bool SubTab(string label, bool selected, float minWidth = 0f, bool disabled = false)
        {
            ParsedLabel p = Parse(label);
            float lineH = MsrImGuiWidgets.LineHeight;
            float padX = MsrImGuiStyle.Space3;
            float h = MsrImGuiWidgets.FrameHeight;
            float contentW = ImGui.CalcTextSize(p.Name).x + MeasureBadges(p);
            float w = Mathf.Ceil(Mathf.Max(minWidth, padX * 2f + contentW));

            Vector2 pos = ImGui.GetCursorScreenPos();
            bool clicked = ImGui.InvisibleButton(label, new Vector2(w, h)) && !disabled;
            bool hovered = !disabled && ImGui.IsItemHovered();
            bool held = !disabled && ImGui.IsItemActive();

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            if (selected)
            {
                dl.AddRectFilled(pos, pos + new Vector2(w, h), MsrImGuiStyle.ToU32(MsrImGuiStyle.CardSelectedBg), MsrImGuiStyle.RadiusMd);
                dl.AddRect(pos, pos + new Vector2(w, h), MsrImGuiStyle.WithAlpha(MsrImGuiStyle.AccentCyan, 0.35f), MsrImGuiStyle.RadiusMd, 1f);
            }
            else if (hovered)
            {
                dl.AddRectFilled(pos, pos + new Vector2(w, h), MsrImGuiStyle.ToU32(held ? MsrImGuiStyle.FrameBgHover : MsrImGuiStyle.FrameBg), MsrImGuiStyle.RadiusMd);
            }

            Vector4 txt = disabled ? MsrImGuiStyle.TextMuted
                        : selected || hovered ? MsrImGuiStyle.TextPrimary
                        : MsrImGuiStyle.TextSecondary;
            float textX = pos.x + Mathf.Floor((w - contentW) * 0.5f);
            float textY = pos.y + Mathf.Floor((h - lineH) * 0.5f);
            dl.AddText(new Vector2(textX, textY), MsrImGuiStyle.ToU32(txt), p.Name);
            DrawBadges(dl, p, textX + ImGui.CalcTextSize(p.Name).x, textY, selected ? MsrImGuiStyle.TextSecondary : MsrImGuiStyle.TextMuted);

            if (_groupOpen) _groupMaxX = Mathf.Max(_groupMaxX, pos.x + w);
            return clicked;
        }

        public static void SubTabsEnd()
        {
            if (!_groupOpen) return;
            _groupOpen = false;
            ImGui.PopStyleVar();
            if (_groupWidths.Count > 512) _groupWidths.Clear();
            _groupWidths[_groupId] = Mathf.Max(0f, _groupMaxX - _groupStart.x);
        }

        // =====================================================================
        // LEVEL 3: FILTER CHIPS & VIEW TOGGLES
        // =====================================================================

        /// <summary>Width a <see cref="FilterChip"/> will take (for right-aligned rows).</summary>
        public static float MeasureFilterChip(string label)
        {
            ParsedLabel p = Parse(label);
            return Mathf.Ceil((MsrImGuiStyle.Space2 + 2f) * 2f + ImGui.CalcTextSize(p.Name).x + MeasureBadges(p));
        }

        /// <summary>
        /// Outlined chip for filters and view toggles. Lays out at full frame height so it lines up with
        /// combos and buttons on the same row; the visible pill is slimmer.
        /// </summary>
        public static bool FilterChip(string label, bool selected, float minWidth = 0f, bool disabled = false)
        {
            ParsedLabel p = Parse(label);
            float lineH = MsrImGuiWidgets.LineHeight;
            float padX = MsrImGuiStyle.Space2 + 2f;
            float h = MsrImGuiWidgets.FrameHeight;
            float contentW = ImGui.CalcTextSize(p.Name).x + MeasureBadges(p);
            float w = Mathf.Ceil(Mathf.Max(minWidth, padX * 2f + contentW));

            Vector2 pos = ImGui.GetCursorScreenPos();
            bool clicked = ImGui.InvisibleButton(label, new Vector2(w, h)) && !disabled;
            bool hovered = !disabled && ImGui.IsItemHovered();

            float pillH = Mathf.Min(h, lineH + 6f);
            Vector2 a = new Vector2(pos.x, pos.y + Mathf.Floor((h - pillH) * 0.5f));
            Vector2 b = a + new Vector2(w, pillH);
            float r = pillH * 0.5f;

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            Vector4 info = MsrImGuiStyle.AccentCyan;
            if (selected && !disabled)
            {
                dl.AddRectFilled(a, b, MsrImGuiStyle.WithAlpha(info, hovered ? 0.30f : 0.22f), r);
                dl.AddRect(a, b, MsrImGuiStyle.WithAlpha(info, 0.80f), r, 1f);
            }
            else
            {
                if (hovered) dl.AddRectFilled(a, b, MsrImGuiStyle.ToU32(MsrImGuiStyle.FrameBg), r);
                dl.AddRect(a, b, MsrImGuiStyle.ToU32(hovered ? MsrImGuiStyle.Border : MsrImGuiStyle.BorderSubtle), r, 1f);
            }

            Vector4 txt = disabled ? MsrImGuiStyle.TextMuted
                        : selected ? MsrImGuiStyle.TextPrimary
                        : hovered ? MsrImGuiStyle.TextPrimary
                        : MsrImGuiStyle.TextSecondary;
            float textX = pos.x + Mathf.Floor((w - contentW) * 0.5f);
            float textY = pos.y + Mathf.Floor((h - lineH) * 0.5f);
            dl.AddText(new Vector2(textX, textY), MsrImGuiStyle.ToU32(txt), p.Name);
            DrawBadges(dl, p, textX + ImGui.CalcTextSize(p.Name).x, textY, MsrImGuiStyle.TextMuted);
            return clicked;
        }

        // =====================================================================
        // QUIET BUTTONS (window chrome, secondary actions)
        // =====================================================================

        public static float MeasureGhostButton(string label)
        {
            return Mathf.Ceil(ImGui.CalcTextSize(VisibleLabel(label ?? string.Empty)).x + MsrImGuiStyle.Space3 * 2f);
        }

        /// <summary>
        /// Low-emphasis button: no fill until hovered. <paramref name="active"/> shows a Brand-tinted "on" state;
        /// <paramref name="hoverTone"/> tints the hover (e.g. Danger for Close).
        /// </summary>
        public static bool GhostButton(string label, bool active = false, MsrTone hoverTone = MsrTone.Neutral)
        {
            string vis = VisibleLabel(label ?? string.Empty);
            float h = MsrImGuiWidgets.FrameHeight;
            float w = MeasureGhostButton(label);
            Vector2 pos = ImGui.GetCursorScreenPos();
            bool clicked = ImGui.InvisibleButton(label, new Vector2(w, h));
            bool hovered = ImGui.IsItemHovered();
            bool held = ImGui.IsItemActive();

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            Vector4 tone = hoverTone == MsrTone.Neutral ? MsrImGuiStyle.TextSecondary : MsrImGuiStyle.ToneColor(hoverTone);
            if (active)
            {
                dl.AddRectFilled(pos, pos + new Vector2(w, h), MsrImGuiStyle.WithAlpha(MsrImGuiStyle.AccentOrange, hovered ? 0.32f : 0.22f), MsrImGuiStyle.RadiusMd);
                dl.AddRect(pos, pos + new Vector2(w, h), MsrImGuiStyle.WithAlpha(MsrImGuiStyle.AccentOrange, 0.75f), MsrImGuiStyle.RadiusMd, 1f);
            }
            else if (hovered)
            {
                dl.AddRectFilled(pos, pos + new Vector2(w, h),
                    hoverTone == MsrTone.Neutral
                        ? MsrImGuiStyle.ToU32(held ? MsrImGuiStyle.FrameBgHover : MsrImGuiStyle.FrameBg)
                        : MsrImGuiStyle.WithAlpha(tone, held ? 0.40f : 0.28f),
                    MsrImGuiStyle.RadiusMd);
            }

            Vector4 txt = active || hovered ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.TextSecondary;
            float lineH = MsrImGuiWidgets.LineHeight;
            dl.AddText(new Vector2(pos.x + MsrImGuiStyle.Space3, pos.y + Mathf.Floor((h - lineH) * 0.5f)), MsrImGuiStyle.ToU32(txt), vis);
            return clicked;
        }
    }
}
