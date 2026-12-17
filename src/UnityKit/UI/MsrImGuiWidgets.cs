using System;
using System.Collections.Generic;
using ImGuiNET;
using UnityEngine;

namespace ModularServerRack.UI
{
    internal enum MsrHintTone
    {
        Info = 0,
        Metric = 1,
        Warn = 2
    }

    internal readonly struct MsrKpiItem
    {
        public readonly string Title;
        public readonly string Value;
        public readonly string Subtext;
        public readonly Vector4 Accent;

        public MsrKpiItem(string title, string value, string subtext, Vector4 accent)
        {
            Title = title;
            Value = value;
            Subtext = subtext;
            Accent = accent;
        }
    }

    internal readonly struct MsrKeyValueRow
    {
        public readonly string Key;
        public readonly string Value;
        public readonly Vector4 ValueColor;

        public MsrKeyValueRow(string key, string value, Vector4 valueColor)
        {
            Key = key;
            Value = value;
            ValueColor = valueColor;
        }
    }

    internal readonly struct MsrChecklistRow
    {
        public readonly string BadgeText;
        public readonly Vector4 BadgeColor;
        public readonly string Requirement;
        public readonly string Needed;
        public readonly string Actual;
        public readonly Vector4 ActualColor;

        public MsrChecklistRow(
            string badgeText,
            Vector4 badgeColor,
            string requirement,
            string needed,
            string actual,
            Vector4 actualColor)
        {
            BadgeText = badgeText;
            BadgeColor = badgeColor;
            Requirement = requirement;
            Needed = needed;
            Actual = actual;
            ActualColor = actualColor;
        }

        public static MsrChecklistRow Create(bool ok, string badgeText, string requirement, string needed, string actual, Vector4? failActualColor = null)
        {
            return new MsrChecklistRow(
                badgeText,
                ok ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.StatusErr,
                requirement,
                needed,
                actual,
                ok ? MsrImGuiStyle.StatusOk : (failActualColor ?? MsrImGuiStyle.StatusWarn));
        }
    }

    /// <summary>
    /// Reusable, font-metric-driven Dear ImGui component kit for Modular Server Rack UIs.
    /// Every button, badge, list card, KPI strip, info callout, search bar, and progress bar
    /// measures actual Stationeers font metrics (CalcTextSize / GetTextLineHeight) so labels
    /// never clip, overlap, or crush across different resolutions or DPI scales.
    /// </summary>
    internal static class MsrImGuiWidgets
    {
        public static float LineHeight => Mathf.Max(14f, ImGui.GetTextLineHeight());
        public static float FrameHeight => Mathf.Max(24f, ImGui.GetFrameHeight());

        /// <summary>
        /// Crash-safe replacement for ImGui.TextColored (cimgui's igTextColored calls C vsprintf,
        /// causing a native access violation on any string containing '%' like "100% SLA" or user input!).
        /// </summary>
        public static void TextColored(Vector4 color, string text)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, color);
            ImGui.TextUnformatted(text ?? string.Empty);
            ImGui.PopStyleColor();
        }

        // =====================================================================
        // 0b. PREDICTABLY LOCATED HOVER HINT BAR CHANNEL (ZERO FLOATING POPUPS)
        // =====================================================================
        private static string _hoverHintTag;
        private static string _hoverHintText;
        private static MsrHintTone _hoverHintTone;

        public static void BeginConsoleFrameHints()
        {
            _hoverHintTag = null;
            _hoverHintText = null;
            _hoverHintTone = MsrHintTone.Info;
        }

        /// <summary>
        /// Routes contextual hover information to the fixed Console Bottom Hint Bar (or modal footer)
        /// instead of spawning a floating cursor-following tooltip.
        /// </summary>
        public static void SetHoverHint(string text, MsrHintTone tone = MsrHintTone.Info, string tag = null)
        {
            if (string.IsNullOrEmpty(text) || !MsrUiRuntime.CursorVisible) return;
            _hoverHintText = text.IndexOf('\n') >= 0
                ? text.Replace("\r\n", " · ").Replace("\n", " · ")
                : text;
            _hoverHintTone = tone;
            _hoverHintTag = tag;
        }

        public static bool TryGetHoverHint(out string tag, out string text, out MsrHintTone tone)
        {
            tag = _hoverHintTag;
            text = _hoverHintText;
            tone = _hoverHintTone;
            return !string.IsNullOrEmpty(_hoverHintText);
        }

        /// <summary>
        /// Draws the active hover hint as a crisp single-line pill + text with zero vertical jitter.
        /// Returns true if a hint was rendered.
        /// </summary>
        public static bool DrawHoverHintLine(float maxWidthPx)
        {
            if (!TryGetHoverHint(out string tag, out string text, out MsrHintTone tone))
                return false;

            Vector4 accent = tone == MsrHintTone.Warn ? MsrImGuiStyle.StatusWarn
                           : tone == MsrHintTone.Metric ? MsrImGuiStyle.UnitCompute
                           : MsrImGuiStyle.AccentCyan;
            string pillText = !string.IsNullOrEmpty(tag)
                ? tag
                : (tone == MsrHintTone.Warn ? "WARN" : tone == MsrHintTone.Metric ? "SPEC" : "INFO");

            float lineH = LineHeight;
            Vector2 p = ImGui.GetCursorScreenPos();
            float pillTextW = ImGui.CalcTextSize(pillText).x;
            float pillW = Mathf.Ceil(pillTextW + 12f);
            ImDrawListPtr dl = ImGui.GetWindowDrawList();

            dl.AddRectFilled(
                new Vector2(p.x, p.y - 1f),
                new Vector2(p.x + pillW, p.y + lineH + 1f),
                MsrImGuiStyle.WithAlpha(accent, 0.22f), 3f);
            dl.AddRect(
                new Vector2(p.x, p.y - 1f),
                new Vector2(p.x + pillW, p.y + lineH + 1f),
                MsrImGuiStyle.WithAlpha(accent, 0.72f), 3f, 1f);
            dl.AddText(new Vector2(p.x + 6f, p.y), MsrImGuiStyle.ToU32(accent), pillText);

            float textX = p.x + pillW + 8f;
            float budget = Mathf.Max(80f, maxWidthPx - pillW - 10f);
            string fitted = TruncateToWidth(text, budget);
            Vector4 msgCol = tone == MsrHintTone.Warn ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.TextPrimary;
            dl.AddText(new Vector2(textX, p.y), MsrImGuiStyle.ToU32(msgCol), fitted);

            ImGui.Dummy(new Vector2(Mathf.Min(maxWidthPx, pillW + 8f + ImGui.CalcTextSize(fitted).x), lineH));
            return true;
        }

        // =====================================================================
        // 1. FONT-METRIC MEASUREMENT & PIXEL-ACCURATE TRUNCATION
        // =====================================================================
        private static string VisibleLabel(string imguiLabel)
        {
            if (string.IsNullOrEmpty(imguiLabel)) return string.Empty;
            int hashIdx = imguiLabel.IndexOf("##", StringComparison.Ordinal);
            return hashIdx >= 0 ? imguiLabel.Substring(0, hashIdx) : imguiLabel;
        }

        public static float MeasureButtonWidth(string label, float minWidth = 0f)
        {
            float textW = ImGui.CalcTextSize(VisibleLabel(label)).x;
            float framePadX = ImGui.GetStyle().FramePadding.x;
            float pad = framePadX * 2f + 10f;
            return Mathf.Max(minWidth, Mathf.Ceil(textW + pad));
        }

        public static float MeasureBadgeWidth(string text)
        {
            return Mathf.Ceil(ImGui.CalcTextSize(text ?? string.Empty).x + 20f);
        }

        /// <summary>
        /// Measures exact pixel width required for an ImGui.BeginCombo so its preview label
        /// and dropdown arrow never clip at any resolution or font scale.
        /// </summary>
        public static float MeasureComboWidth(string previewText, float minWidth = 0f, float maxWidth = 0f)
        {
            ImGuiStylePtr st = ImGui.GetStyle();
            float textW = ImGui.CalcTextSize(previewText ?? string.Empty).x;
            float arrowW = ImGui.GetFrameHeight();
            float w = Mathf.Ceil(textW + arrowW + st.FramePadding.x * 2f + 16f);
            if (minWidth > 0f && w < minWidth) w = minWidth;
            if (maxWidth > 0f && w > maxWidth) w = maxWidth;
            return w;
        }

        /// <summary>
        /// Auto-sized Dear ImGui combo box wrapper that measures the active preview label via
        /// <see cref="MeasureComboWidth"/> so labels never clip at any resolution or font scale.
        /// Call <see cref="ImGui.EndCombo"/> when this returns true.
        /// </summary>
        public static bool BeginAutoCombo(string id, string previewText, float minWidth = 0f, float maxWidth = 0f)
        {
            ImGui.SetNextItemWidth(MeasureComboWidth(previewText, minWidth, maxWidth));
            return ImGui.BeginCombo(id, previewText ?? string.Empty);
        }

        public static Vector2 MeasureBadgeSize(string text)
        {
            Vector2 ts = ImGui.CalcTextSize(text ?? string.Empty);
            return new Vector2(Mathf.Ceil(ts.x + 20f), Mathf.Ceil(ts.y + 6f));
        }

        /// <summary>
        /// Moves cursor horizontally to right-align a block of known width inside the remaining
        /// available region (automatically respects active vertical scrollbars and padding).
        /// </summary>
        public static void AlignRight(float contentWidthPx, float minGap = 0f)
        {
            float avail = ImGui.GetContentRegionAvail().x;
            float offset = avail - contentWidthPx;
            if (offset > minGap)
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + offset);
            else if (minGap > 0f)
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + minGap);
        }

        /// <summary>
        /// Truncates a string with an ellipsis strictly by rendered pixel width using CalcTextSize.
        /// </summary>
        public static string TruncateToWidth(string text, float maxWidthPx)
        {
            if (string.IsNullOrEmpty(text) || maxWidthPx <= 8f) return string.Empty;
            if (ImGui.CalcTextSize(text).x <= maxWidthPx) return text;

            const string ellipsis = "...";
            float ellW = ImGui.CalcTextSize(ellipsis).x;
            float budget = maxWidthPx - ellW;
            if (budget <= 0f) return string.Empty;

            int lo = 0;
            int hi = text.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) >> 1;
                if (ImGui.CalcTextSize(text.Substring(0, mid)).x <= budget)
                    lo = mid;
                else
                    hi = mid - 1;
            }
            return lo > 0 ? text.Substring(0, lo).TrimEnd() + ellipsis : ellipsis;
        }

        // =====================================================================
        // 2. AUTO-SIZING PILL BUTTON & STATUS BADGE
        // =====================================================================
        public static bool Button(string label, MsrButtonTone tone, float minWidth = 0f, float fixedHeight = 0f)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, tone.Normal);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, tone.Hover);
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, tone.Active);
            // When no explicit minWidth is requested, pass Vector2.zero so Dear ImGui's native C++
            // layout sizes the button to exact text width + FramePadding*2 (never clips!).
            bool clicked;
            if (minWidth > 0f)
            {
                float w = MeasureButtonWidth(label, minWidth);
                clicked = ImGui.Button(label, new Vector2(w, fixedHeight));
            }
            else if (fixedHeight > 0f)
            {
                clicked = ImGui.Button(label, new Vector2(0f, fixedHeight));
            }
            else
            {
                clicked = ImGui.Button(label);
            }
            ImGui.PopStyleColor(3);
            return clicked;
        }

        public static void Badge(string text, Vector4 fg)
        {
            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            Vector2 pos = ImGui.GetCursorScreenPos();
            Vector2 pad = new Vector2(10f, 3f);
            Vector2 txtSize = ImGui.CalcTextSize(text ?? string.Empty);
            Vector2 size = new Vector2(Mathf.Ceil(txtSize.x + pad.x * 2f), Mathf.Ceil(txtSize.y + pad.y * 2f));

            dl.AddRectFilled(pos, pos + size, MsrImGuiStyle.WithAlpha(fg, 0.18f), 4f);
            dl.AddRect(pos, pos + size, MsrImGuiStyle.WithAlpha(fg, 0.72f), 4f, 1f);
            dl.AddText(pos + pad, MsrImGuiStyle.ToU32(fg), text ?? string.Empty);
            ImGui.Dummy(size);
        }

        public static float MeasureChipButtonWidth(string text)
        {
            return Mathf.Ceil(ImGui.CalcTextSize(text ?? string.Empty).x + 12f);
        }

        /// <summary>
        /// Compact interactive pill button matching <see cref="Badge"/> height so it fits cleanly
        /// inside dense table rows without increasing row height or clipping text.
        /// </summary>
        public static bool ChipButton(string id, string text, Vector4 fg, bool disabled = false)
        {
            Vector2 pad = new Vector2(6f, 2f);
            Vector2 txtSize = ImGui.CalcTextSize(text ?? string.Empty);
            Vector2 size = new Vector2(Mathf.Ceil(txtSize.x + pad.x * 2f), Mathf.Ceil(txtSize.y + pad.y * 2f));
            Vector2 pos = ImGui.GetCursorScreenPos();

            bool clicked = ImGui.InvisibleButton(id, size) && !disabled;
            bool hovered = !disabled && ImGui.IsItemHovered();
            bool active = !disabled && ImGui.IsItemActive();

            Vector4 col = disabled ? MsrImGuiStyle.TextMuted : fg;
            float bgAlpha = disabled ? 0.08f : active ? 0.44f : hovered ? 0.30f : 0.18f;
            float brdAlpha = disabled ? 0.30f : hovered ? 0.95f : 0.72f;

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            dl.AddRectFilled(pos, pos + size, MsrImGuiStyle.WithAlpha(col, bgAlpha), 4f);
            dl.AddRect(pos, pos + size, MsrImGuiStyle.WithAlpha(col, brdAlpha), 4f, 1f);
            dl.AddText(pos + pad, MsrImGuiStyle.ToU32(col), text ?? string.Empty);
            return clicked;
        }

        // =====================================================================
        // 3. SECTION HEADER & AUTO-HEIGHT INFO CALLOUT BOX
        // =====================================================================
        public static void SectionHeader(string title, string rightHint = null, Vector4? titleColor = null)
        {
            float avail = ImGui.GetContentRegionAvail().x;
            float rightW = string.IsNullOrEmpty(rightHint) ? 0f : ImGui.CalcTextSize(rightHint).x + 10f;
            float titleBudget = Mathf.Max(60f, avail - rightW);

            TextColored(titleColor ?? MsrImGuiStyle.TextSecondary, TruncateToWidth(title, titleBudget));
            if (!string.IsNullOrEmpty(rightHint) && avail > rightW + 40f)
            {
                ImGui.SameLine();
                AlignRight(ImGui.CalcTextSize(rightHint).x, minGap: 6f);
                TextColored(MsrImGuiStyle.TextMuted, rightHint);
            }
            ImGui.Separator();
        }

        /// <summary>
        /// Auto-sizing structured InfoBox card with colored left accent bar, optional status pill,
        /// cleanly wrapped body text, and optional interactive action row. Uses ImDrawList channels
        /// so card height always adapts cleanly to wrapped text with zero clipping.
        /// </summary>
        public static void InfoBox(
            string id,
            string title,
            string body,
            Vector4 accent,
            string badgeText = null,
            Action drawFooter = null)
        {
            ImGui.PushID(id);
            float totalW = ImGui.GetContentRegionAvail().x;
            const float padL = 18f;
            const float padR = 14f;
            const float padY = 12f;

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            Vector2 outerStart = ImGui.GetCursorScreenPos();
            bool splitOpen = false;
            bool groupOpen = false;
            bool wrapOpen = false;

            try
            {
                dl.ChannelsSplit(2);
                splitOpen = true;
                dl.ChannelsSetCurrent(1);

                ImGui.SetCursorScreenPos(outerStart + new Vector2(padL, padY));
                ImGui.BeginGroup();
                groupOpen = true;
                // CRITICAL: PushTextWrapPos expects WINDOW-LOCAL X (NOT screen-space outerStart.x!)
                float wrapLocalX = ImGui.GetCursorPosX() + Mathf.Max(80f, totalW - padL - padR);
                ImGui.PushTextWrapPos(wrapLocalX);
                wrapOpen = true;

                if (!string.IsNullOrEmpty(badgeText))
                {
                    Badge(badgeText, accent);
                    if (!string.IsNullOrEmpty(title))
                        ImGui.SameLine();
                }

                if (!string.IsNullOrEmpty(title))
                    TextColored(MsrImGuiStyle.TextPrimary, title);

                if (!string.IsNullOrEmpty(body))
                {
                    ImGui.Spacing();
                    TextColored(MsrImGuiStyle.TextSecondary, body);
                }

                if (drawFooter != null)
                {
                    ImGui.Spacing();
                    drawFooter();
                }

                ImGui.PopTextWrapPos();
                wrapOpen = false;
                ImGui.EndGroup();
                groupOpen = false;

                Vector2 contentMax = ImGui.GetItemRectMax();
                Vector2 outerMax = new Vector2(outerStart.x + totalW, Mathf.Max(outerStart.y + 44f, contentMax.y + padY));

                dl.ChannelsSetCurrent(0);
                dl.AddRectFilled(outerStart, outerMax, MsrImGuiStyle.ToU32(MsrImGuiStyle.CardBg), 6f);
                dl.AddRect(outerStart, outerMax, MsrImGuiStyle.ToU32(MsrImGuiStyle.Border), 6f, 1f);
                dl.AddRectFilled(
                    outerStart + new Vector2(1f, 5f),
                    new Vector2(outerStart.x + 5.5f, outerMax.y - 5f),
                    MsrImGuiStyle.ToU32(accent), 2f);
                dl.ChannelsMerge();
                splitOpen = false;

                ImGui.SetCursorScreenPos(new Vector2(outerStart.x, outerMax.y));
                ImGui.Dummy(Vector2.zero);
            }
            finally
            {
                if (wrapOpen) ImGui.PopTextWrapPos();
                if (groupOpen) ImGui.EndGroup();
                if (splitOpen) dl.ChannelsMerge();
                ImGui.PopID();
            }
        }

        // =====================================================================
        // 4. RESPONSIVE KPI CARD STRIP
        // =====================================================================
        public static void KpiStrip(params MsrKpiItem[] items)
        {
            if (items == null || items.Length == 0) return;

            float availW = ImGui.GetContentRegionAvail().x;
            float gap = 10f;
            float cardW = Mathf.Max(140f, Mathf.Floor((availW - gap * (items.Length - 1)) / items.Length));
            float lineH = LineHeight;
            float cardH = Mathf.Ceil(lineH * 3f + 30f);

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            for (int i = 0; i < items.Length; i++)
            {
                if (i > 0) ImGui.SameLine(0f, gap);
                MsrKpiItem item = items[i];
                Vector2 pos = ImGui.GetCursorScreenPos();
                Vector2 max = pos + new Vector2(cardW, cardH);
                float textBudget = cardW - 28f;

                dl.AddRectFilled(pos, max, MsrImGuiStyle.ToU32(MsrImGuiStyle.CardBg), 6f);
                dl.AddRect(pos, max, MsrImGuiStyle.ToU32(MsrImGuiStyle.Border), 6f, 1f);
                dl.AddRectFilled(pos + new Vector2(1f, 6f), pos + new Vector2(5.5f, cardH - 6f), MsrImGuiStyle.ToU32(item.Accent), 2f);

                float y1 = 9f;
                float y2 = y1 + lineH + 5f;
                float y3 = y2 + lineH + 5f;

                dl.AddText(pos + new Vector2(15f, y1), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextSecondary), TruncateToWidth(item.Title, textBudget));
                dl.AddText(pos + new Vector2(15f, y2), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), TruncateToWidth(item.Value, textBudget));
                dl.AddText(pos + new Vector2(15f, y3), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted), TruncateToWidth(item.Subtext, textBudget));

                ImGui.Dummy(new Vector2(cardW, cardH));
            }
        }

        public static int KpiStripInteractive(
            string idPrefix,
            in MsrKpiItem c0,
            in MsrKpiItem c1,
            in MsrKpiItem c2,
            in MsrKpiItem c3,
            in MsrKpiItem c4)
        {
            int clicked = -1;
            float availW = ImGui.GetContentRegionAvail().x;
            float gap = 10f;
            float cardW = Mathf.Max(140f, Mathf.Floor((availW - gap * 4f) / 5f));
            float lineH = LineHeight;
            float cardH = Mathf.Ceil(lineH * 3f + 30f);
            float y1 = 9f;
            float y2 = y1 + lineH + 5f;
            float y3 = y2 + lineH + 5f;
            float textBudget = cardW - 28f;

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            for (int i = 0; i < 5; i++)
            {
                if (i > 0) ImGui.SameLine(0f, gap);
                MsrKpiItem item = i == 0 ? c0 : i == 1 ? c1 : i == 2 ? c2 : i == 3 ? c3 : c4;
                Vector2 pos = ImGui.GetCursorScreenPos();
                Vector2 max = pos + new Vector2(cardW, cardH);

                ImGui.PushID(idPrefix);
                ImGui.PushID(i);
                bool pressed = ImGui.InvisibleButton("##kpiBtn", new Vector2(cardW, cardH));
                bool hovered = ImGui.IsItemHovered();
                ImGui.PopID();
                ImGui.PopID();

                if (pressed) clicked = i;

                Vector4 bgCol = hovered ? MsrImGuiStyle.CardHoverBg : MsrImGuiStyle.CardBg;
                Vector4 brdCol = hovered ? item.Accent : MsrImGuiStyle.Border;
                dl.AddRectFilled(pos, max, MsrImGuiStyle.ToU32(bgCol), 6f);
                dl.AddRect(pos, max, MsrImGuiStyle.ToU32(brdCol), 6f, hovered ? 1.5f : 1f);
                dl.AddRectFilled(pos + new Vector2(1f, 6f), pos + new Vector2(5.5f, cardH - 6f), MsrImGuiStyle.ToU32(item.Accent), 2f);

                dl.AddText(pos + new Vector2(15f, y1), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextSecondary), TruncateToWidth(item.Title, textBudget));
                dl.AddText(pos + new Vector2(15f, y2), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), TruncateToWidth(item.Value, textBudget));
                dl.AddText(pos + new Vector2(15f, y3), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted), TruncateToWidth(item.Subtext, textBudget));
            }
            return clicked;
        }

        // =====================================================================
        // 5. SEARCH INPUT WITH PLACEHOLDER & CLEAR BUTTON
        // =====================================================================
        public static bool SearchInput(string id, ref string text, string placeholder, float width = 280f, uint maxLen = 64)
        {
            ImGui.PushID(id);
            bool hasText = !string.IsNullOrEmpty(text);
            float clearBtnW = hasText ? MeasureButtonWidth("X", 28f) + MsrImGuiStyle.ItemSpacing.x : 0f;

            ImGui.SetNextItemWidth(Mathf.Max(120f, width - clearBtnW));
            bool changed = ImGui.InputText("##Search", ref text, maxLen);

            if (string.IsNullOrEmpty(text) && !ImGui.IsItemActive())
            {
                Vector2 p = ImGui.GetItemRectMin();
                ImGui.GetWindowDrawList().AddText(
                    p + new Vector2(MsrImGuiStyle.FramePadding.x, MsrImGuiStyle.FramePadding.y),
                    MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted),
                    placeholder ?? string.Empty);
            }

            if (hasText)
            {
                ImGui.SameLine();
                if (Button("X##ClearSearch", MsrImGuiStyle.ToneDark, minWidth: 28f))
                {
                    text = string.Empty;
                    changed = true;
                }
            }

            ImGui.PopID();
            return changed;
        }

        // =====================================================================
        // 6. REUSABLE SELECTABLE LIST CARD (Racks, Wireless Networks, VMs, Contracts)
        // =====================================================================
        public static bool SelectableCard(
            string id,
            string title,
            string subtitle,
            Vector4 dotColor,
            bool selected,
            string rightTag = null,
            Vector4? rightTagColor = null,
            Vector4? borderColor = null,
            float? progressFrac = null,
            Vector4? progressColor = null)
        {
            ImGui.PushID(id);
            float lineH = LineHeight;
            float w = ImGui.GetContentRegionAvail().x;
            bool hasBar = progressFrac.HasValue;
            float h = Mathf.Ceil(lineH * 2f + (hasBar ? 22f : 16f));
            Vector2 pos = ImGui.GetCursorScreenPos();

            bool clicked = ImGui.InvisibleButton("##CardBtn", new Vector2(w, h));
            bool hovered = ImGui.IsItemHovered();

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            Vector4 bg = selected ? MsrImGuiStyle.CardSelectedBg
                       : hovered ? MsrImGuiStyle.CardHoverBg
                       : MsrImGuiStyle.CardBg;
            Vector4 bdr = selected ? MsrImGuiStyle.AccentOrange
                        : borderColor.HasValue ? borderColor.Value
                        : hovered ? MsrImGuiStyle.Border
                        : MsrImGuiStyle.BorderSubtle;

            dl.AddRectFilled(pos, pos + new Vector2(w, h), MsrImGuiStyle.ToU32(bg), 5f);
            dl.AddRect(pos, pos + new Vector2(w, h), MsrImGuiStyle.ToU32(bdr), 5f, selected ? 1.6f : 1f);

            // Status indicator dot aligned with top text line
            dl.AddCircleFilled(pos + new Vector2(13f, 7f + lineH * 0.5f), 4.5f, MsrImGuiStyle.ToU32(dotColor), 12);

            float rightPad = 10f;
            if (!string.IsNullOrEmpty(rightTag))
            {
                float tagW = ImGui.CalcTextSize(rightTag).x;
                rightPad = tagW + 18f;
                dl.AddText(
                    new Vector2(pos.x + w - tagW - 10f, pos.y + 7f),
                    MsrImGuiStyle.ToU32(rightTagColor ?? MsrImGuiStyle.TextSecondary),
                    rightTag);
            }

            float titleBudget = Mathf.Max(40f, w - 34f - rightPad);
            float subBudget = Mathf.Max(40f, w - 36f);

            dl.AddText(pos + new Vector2(26f, 7f), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), TruncateToWidth(title, titleBudget));
            dl.AddText(pos + new Vector2(26f, 9f + lineH), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted), TruncateToWidth(subtitle, subBudget));

            if (hasBar)
            {
                float trackX0 = pos.x + 8f;
                float trackX1 = pos.x + w - 8f;
                float trackY0 = pos.y + h - 5f;
                float trackY1 = pos.y + h - 2f;
                dl.AddRectFilled(new Vector2(trackX0, trackY0), new Vector2(trackX1, trackY1), MsrImGuiStyle.ToU32(MsrImGuiStyle.ChildBg), 1.5f);
                float fillW = Mathf.Round((trackX1 - trackX0) * Mathf.Clamp01(progressFrac.Value));
                if (fillW >= 2f)
                {
                    dl.AddRectFilled(
                        new Vector2(trackX0, trackY0),
                        new Vector2(trackX0 + fillW, trackY1),
                        MsrImGuiStyle.WithAlpha(progressColor ?? dotColor, 0.85f),
                        1.5f);
                }
            }

            ImGui.PopID();
            return clicked;
        }

        // =====================================================================
        // 7. CRISP VECTOR USAGE / PROGRESS BAR (Clean Cell Padding + High Contrast)
        // =====================================================================
        public static void UsageBar(float fraction, string overlayText, Vector4 fillColor, float height = 0f)
        {
            float clamped = Mathf.Clamp01(fraction);
            float w = Mathf.Max(60f, ImGui.GetContentRegionAvail().x - 4f);
            float h = height > 0f ? height : Mathf.Ceil(LineHeight + 6f);

            Vector2 pos = ImGui.GetCursorScreenPos() + new Vector2(2f, 2f);
            Vector2 max = pos + new Vector2(w, h);
            ImDrawListPtr dl = ImGui.GetWindowDrawList();

            // Dark track + subtle border
            dl.AddRectFilled(pos, max, MsrImGuiStyle.ToU32(MsrImGuiStyle.ChildBg), 4f);
            dl.AddRect(pos, max, MsrImGuiStyle.ToU32(MsrImGuiStyle.BorderSubtle), 4f, 1f);

            // Colored fill (controlled alpha so overlaid light text stays high-contrast on bright hues,
            // paired with a crisp 2px full-brightness bottom accent rail)
            float fillW = Mathf.Round((w - 2f) * clamped);
            if (fillW >= 3f)
            {
                dl.AddRectFilled(
                    pos + new Vector2(1f, 1f),
                    new Vector2(pos.x + 1f + fillW, max.y - 1f),
                    MsrImGuiStyle.WithAlpha(fillColor, 0.44f), 3f);
                dl.AddRectFilled(
                    new Vector2(pos.x + 1f, max.y - 3f),
                    new Vector2(pos.x + 1f + fillW, max.y - 1f),
                    MsrImGuiStyle.WithAlpha(fillColor, 0.92f), 1.5f);
            }

            // Centered crisp label with subtle dark drop-shadow, guaranteed clamped inside bar bounds
            if (!string.IsNullOrEmpty(overlayText))
            {
                string fitted = TruncateToWidth(overlayText, Mathf.Max(20f, w - 12f));
                Vector2 ts = ImGui.CalcTextSize(fitted);
                Vector2 txtPos = new Vector2(
                    pos.x + Mathf.Max(6f, Mathf.Floor((w - ts.x) * 0.5f)),
                    pos.y + Mathf.Floor((h - ts.y) * 0.5f));
                dl.AddText(txtPos + new Vector2(1f, 1f), MsrImGuiStyle.ToU32(new Vector4(0f, 0f, 0f, 0.92f)), fitted);
                dl.AddText(txtPos, MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), fitted);
            }

            ImGui.Dummy(new Vector2(w + 4f, h + 4f));
        }

        /// <summary>
        /// Compact 2-tier custom-drawn resource micro-bar (muted label + right-aligned percentage
        /// over a sleek 5 px colored track) for dense cluster and host overview cards.
        /// </summary>
        public static void DrawMiniPoolBar(
            ImDrawListPtr dl,
            float x,
            float y,
            float width,
            string label,
            float fraction,
            string valueText,
            Vector4 fillColor)
        {
            float lh = LineHeight;
            dl.AddText(new Vector2(x, y), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted), label ?? string.Empty);
            string val = valueText ?? string.Empty;
            float valW = ImGui.CalcTextSize(val).x;
            dl.AddText(
                new Vector2(x + width - valW, y),
                MsrImGuiStyle.ToU32(fraction > 0.005f ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.TextMuted),
                val);

            float trackY = y + lh + 2f;
            const float trackH = 5f;
            dl.AddRectFilled(
                new Vector2(x, trackY),
                new Vector2(x + width, trackY + trackH),
                MsrImGuiStyle.ToU32(MsrImGuiStyle.ChildBg),
                2.5f);

            float clamped = Mathf.Clamp01(fraction);
            if (clamped > 0.005f)
            {
                float fillW = Mathf.Max(4f, width * clamped);
                dl.AddRectFilled(
                    new Vector2(x, trackY),
                    new Vector2(x + fillW, trackY + trackH),
                    MsrImGuiStyle.ToU32(fillColor),
                    2.5f);
            }
        }

        /// <summary>
        /// Dual-layer utilization bar drawing a subtle translucent reserved-quota band behind a crisp
        /// solid live-usage fill (with a vertical boundary tick when reserved differs from live).
        /// </summary>
        public static void DualUsageBar(
            float liveFraction,
            float reservedFraction,
            string overlayText,
            Vector4 fillColor,
            float height = 0f,
            string tooltip = null)
        {
            float clampedLive = Mathf.Clamp01(liveFraction);
            float clampedRes = Mathf.Clamp01(reservedFraction);
            float w = Mathf.Max(60f, ImGui.GetContentRegionAvail().x - 4f);
            float h = height > 0f ? height : Mathf.Ceil(LineHeight + 6f);

            Vector2 pos = ImGui.GetCursorScreenPos() + new Vector2(2f, 2f);
            Vector2 max = pos + new Vector2(w, h);
            ImDrawListPtr dl = ImGui.GetWindowDrawList();

            dl.AddRectFilled(pos, max, MsrImGuiStyle.ToU32(MsrImGuiStyle.ChildBg), 4f);
            dl.AddRect(pos, max, MsrImGuiStyle.ToU32(MsrImGuiStyle.BorderSubtle), 4f, 1f);

            float innerW = w - 2f;
            float resW = Mathf.Round(innerW * clampedRes);
            if (resW >= 3f)
            {
                dl.AddRectFilled(
                    pos + new Vector2(1f, 1f),
                    new Vector2(pos.x + 1f + resW, max.y - 1f),
                    MsrImGuiStyle.WithAlpha(fillColor, 0.24f), 3f);
            }

            float liveW = Mathf.Round(innerW * clampedLive);
            if (liveW >= 3f)
            {
                dl.AddRectFilled(
                    pos + new Vector2(1f, 1f),
                    new Vector2(pos.x + 1f + liveW, max.y - 1f),
                    MsrImGuiStyle.WithAlpha(fillColor, 0.82f), 3f);
            }

            if (resW >= 4f && Mathf.Abs(resW - liveW) >= 2f)
            {
                float tickX = pos.x + 1f + resW;
                dl.AddLine(
                    new Vector2(tickX, pos.y + 1.5f),
                    new Vector2(tickX, max.y - 1.5f),
                    MsrImGuiStyle.WithAlpha(fillColor, 0.95f), 1.5f);
            }

            if (!string.IsNullOrEmpty(overlayText))
            {
                string fitted = TruncateToWidth(overlayText, Mathf.Max(20f, w - 12f));
                Vector2 ts = ImGui.CalcTextSize(fitted);
                Vector2 txtPos = new Vector2(
                    pos.x + Mathf.Max(6f, Mathf.Floor((w - ts.x) * 0.5f)),
                    pos.y + Mathf.Floor((h - ts.y) * 0.5f));
                dl.AddText(txtPos + new Vector2(1f, 1f), MsrImGuiStyle.ToU32(new Vector4(0f, 0f, 0f, 0.85f)), fitted);
                dl.AddText(txtPos, MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), fitted);
            }

            ImGui.Dummy(new Vector2(w + 4f, h + 4f));
            if (!string.IsNullOrEmpty(tooltip) && ImGui.IsItemHovered())
                SetHoverHint(tooltip, MsrHintTone.Metric, "POOL");
        }

        // =====================================================================
        // 8. REUSABLE KEY-VALUE TABLE & HARDWARE SLOT GRID TABLE
        // =====================================================================
        public static void KeyValueTable(string id, float keyColWidth, params MsrKeyValueRow[] rows)
        {
            if (rows == null || rows.Length == 0) return;

            ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable(id, 2, flags))
            {
                ImGui.TableSetupColumn("Property", ImGuiTableColumnFlags.WidthFixed, keyColWidth);
                ImGui.TableSetupColumn("Value", ImGuiTableColumnFlags.WidthStretch, 1f);
                ImGui.TableHeadersRow();

                float rowH = Mathf.Ceil(LineHeight + 12f);
                for (int i = 0; i < rows.Length; i++)
                {
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);
                    ImGui.TableSetColumnIndex(0);
                    TextColored(MsrImGuiStyle.TextSecondary, rows[i].Key);
                    ImGui.TableSetColumnIndex(1);
                    TextColored(rows[i].ValueColor, rows[i].Value);
                }
                ImGui.EndTable();
            }
        }

        /// <summary>
        /// Reusable 4-column compliance / pre-flight checklist table ([Status Badge | Requirement | Needed | Actual]).
        /// </summary>
        public static void StatusChecklistTable(
            string id,
            IReadOnlyList<MsrChecklistRow> rows,
            string requirementHeader = "Requirement",
            string neededHeader = "Needed",
            string actualHeader = "Available",
            string widestBadgeHint = "BLOCKED")
        {
            if (rows == null || rows.Count == 0) return;

            ImGuiStylePtr st = ImGui.GetStyle();
            float maxBadgeW = MeasureBadgeWidth(widestBadgeHint);
            for (int i = 0; i < rows.Count; i++)
            {
                float bw = MeasureBadgeWidth(rows[i].BadgeText);
                if (bw > maxBadgeW) maxBadgeW = bw;
            }
            float stW = Mathf.Max(82f, maxBadgeW + st.CellPadding.x * 2f + 6f);

            ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable(id, 4, flags))
            {
                ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, stW);
                ImGui.TableSetupColumn(requirementHeader, ImGuiTableColumnFlags.WidthStretch, 1.15f);
                ImGui.TableSetupColumn(neededHeader, ImGuiTableColumnFlags.WidthStretch, 1.05f);
                ImGui.TableSetupColumn(actualHeader, ImGuiTableColumnFlags.WidthStretch, 1.30f);
                ImGui.TableHeadersRow();

                float rowH = Mathf.Ceil(LineHeight + 10f);
                for (int i = 0; i < rows.Count; i++)
                {
                    MsrChecklistRow r = rows[i];
                    ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);
                    ImGui.TableSetColumnIndex(0);
                    Badge(r.BadgeText, r.BadgeColor);
                    ImGui.TableSetColumnIndex(1);
                    TextEllipsis(MsrImGuiStyle.TextPrimary, r.Requirement);
                    ImGui.TableSetColumnIndex(2);
                    TextEllipsis(MsrImGuiStyle.TextSecondary, r.Needed);
                    ImGui.TableSetColumnIndex(3);
                    TextEllipsis(r.ActualColor, r.Actual);
                }
                ImGui.EndTable();
            }
        }

        public static void SlotGridTable(
            string id,
            string heading,
            string countBadge,
            List<MsrSlotSnapshot> slots,
            int start,
            int count,
            Func<MsrSlotSnapshot, string> partNameFormatter)
        {
            TextColored(MsrImGuiStyle.TextSecondary, heading);
            ImGui.SameLine();
            Badge(countBadge, MsrImGuiStyle.AccentCyan);
            ImGui.Spacing();

            ImGuiTableFlags flags = ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg |
                                    ImGuiTableFlags.SizingStretchSame | ImGuiTableFlags.PadOuterX;
            if (ImGui.BeginTable(id, 2, flags))
            {
                int end = Math.Min(start + count, slots.Count);
                float rowH = Mathf.Ceil(LineHeight + 14f);

                // Measure widest slot label in this group for crisp column alignment
                float labelColW = 78f;
                for (int i = start; i < end; i++)
                    labelColW = Mathf.Max(labelColW, ImGui.CalcTextSize(slots[i].SlotLabel).x + 12f);

                for (int i = start; i < end; i++)
                {
                    if ((i - start) % 2 == 0)
                        ImGui.TableNextRow(ImGuiTableRowFlags.None, rowH);

                    ImGui.TableSetColumnIndex((i - start) % 2);
                    MsrSlotSnapshot ss = slots[i];

                    float startX = ImGui.GetCursorPosX();
                    TextColored(MsrImGuiStyle.TextMuted, ss.SlotLabel);
                    ImGui.SameLine();
                    ImGui.SetCursorPosX(startX + labelColW);

                    if (ss.IsOccupied)
                    {
                        if (ss.InstalledKind == MsrComponentKind.FirewallModule)
                        {
                            Badge("FW", MsrImGuiStyle.StatusErr);
                            ImGui.SameLine();
                            string fwId = ss.FirewallRef != null ? $"Firewall ({ss.FirewallRef.MgmtNetworkId})" : "Firewall & Mgmt";
                            float budget = Mathf.Max(60f, ImGui.GetContentRegionAvail().x);
                            TextColored(MsrImGuiStyle.TextPrimary, TruncateToWidth(fwId, budget));
                        }
                        else
                        {
                            Badge($"T{ss.InstalledTier}", MsrImGuiStyle.GetTierVec(ss.InstalledTier));
                            ImGui.SameLine();
                            float budget = Mathf.Max(60f, ImGui.GetContentRegionAvail().x);
                            TextColored(MsrImGuiStyle.TextPrimary, TruncateToWidth(partNameFormatter(ss), budget));
                        }
                    }
                    else
                    {
                        TextColored(MsrImGuiStyle.TextMuted, "— Empty —");
                    }
                }
                ImGui.EndTable();
            }
        }

        // =====================================================================
        // 9. CONTROL BUTTON, TEXT ELLIPSIS & PLACEHOLDER INPUT
        // =====================================================================

        /// <summary>
        /// Action pill button that automatically renders muted and non-interactive when <paramref name="disabled"/> is true.
        /// </summary>
        public static bool ControlButton(string label, MsrButtonTone tone, bool disabled, float minWidth = 0f, float fixedHeight = 0f)
        {
            if (!disabled) return Button(label, tone, minWidth, fixedHeight);

            var muted = new MsrButtonTone(MsrImGuiStyle.ToneDark.Normal, MsrImGuiStyle.ToneDark.Normal, MsrImGuiStyle.ToneDark.Normal);
            ImGui.PushStyleColor(ImGuiCol.Text, MsrImGuiStyle.TextMuted);
            Button(label, muted, minWidth, fixedHeight);
            ImGui.PopStyleColor();
            return false;
        }

        /// <summary>
        /// Truncates <paramref name="text"/> to fit <paramref name="maxWidthPx"/> (or remaining region width)
        /// and routes the full text to the bottom hint bar only when truncated.
        /// </summary>
        public static string TextEllipsis(Vector4 color, string text, float maxWidthPx = 0f, string tooltipWhenTruncated = null)
        {
            string raw = text ?? string.Empty;
            float budget = maxWidthPx > 0f ? maxWidthPx : Mathf.Max(40f, ImGui.GetContentRegionAvail().x);
            string fitted = TruncateToWidth(raw, budget);
            TextColored(color, fitted);
            if (fitted != raw && ImGui.IsItemHovered())
                SetHoverHint(tooltipWhenTruncated ?? raw, MsrHintTone.Info, "TEXT");
            return fitted;
        }

        /// <summary>
        /// Text input with a muted pixel-truncated placeholder overlay when empty and unfocused.
        /// </summary>
        public static bool InputTextWithPlaceholder(
            string id,
            ref string text,
            uint maxLen,
            string placeholder,
            float width,
            ImGuiInputTextFlags flags = ImGuiInputTextFlags.None)
        {
            if (text == null) text = string.Empty;
            ImGui.SetNextItemWidth(width);
            bool submitted = ImGui.InputText(id, ref text, maxLen, flags);
            if (string.IsNullOrEmpty(text) && !ImGui.IsItemActive() && !string.IsNullOrEmpty(placeholder))
            {
                Vector2 p = ImGui.GetItemRectMin();
                float phBudget = Mathf.Max(40f, width - MsrImGuiStyle.FramePadding.x * 2f);
                ImGui.GetWindowDrawList().AddText(
                    p + MsrImGuiStyle.FramePadding,
                    MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted),
                    TruncateToWidth(placeholder, phBudget));
            }
            return submitted;
        }

        // =====================================================================
        // 10. FRAMED CARD, BADGED SECTION HEADER & COLLAPSIBLE BUCKET HEADER
        // =====================================================================

        /// <summary>
        /// Auto-sizing framed card with left accent stripe for headers and panels.
        /// Uses ImDrawList ChannelsSplit(2); never nest InfoBox or another FramedCard inside drawBody.
        /// </summary>
        private static int _framedCardDepth;

        public static void FramedCard(
            string id,
            Vector4 bgCol,
            Vector4 borderCol,
            Vector4 stripeCol,
            float stripeWidth,
            Action<float> drawBody)
        {
            ImGui.PushID(id);
            float totalW = ImGui.GetContentRegionAvail().x;
            const float padL = 14f;
            const float padR = 12f;
            const float padY = 9f;

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            Vector2 outerStart = ImGui.GetCursorScreenPos();
            bool isNested = _framedCardDepth > 0;
            bool splitOpen = false;
            bool groupOpen = false;

            _framedCardDepth++;
            try
            {
                if (!isNested)
                {
                    dl.ChannelsSplit(2);
                    splitOpen = true;
                    dl.ChannelsSetCurrent(1);
                }

                ImGui.SetCursorScreenPos(outerStart + new Vector2(padL, padY));
                ImGui.BeginGroup();
                groupOpen = true;
                drawBody?.Invoke(padR);
                ImGui.EndGroup();
                groupOpen = false;

                Vector2 contentMax = ImGui.GetItemRectMax();
                Vector2 outerMax = new Vector2(outerStart.x + totalW, Mathf.Max(outerStart.y + 38f, contentMax.y + padY));

                if (!isNested)
                {
                    dl.ChannelsSetCurrent(0);
                    dl.AddRectFilled(outerStart, outerMax, MsrImGuiStyle.ToU32(bgCol), 6f);
                }
                dl.AddRect(outerStart, outerMax, MsrImGuiStyle.ToU32(borderCol), 6f, 1f);
                if (stripeWidth > 0.5f)
                {
                    dl.AddRectFilled(
                        outerStart + new Vector2(1f, 5f),
                        new Vector2(outerStart.x + 1f + stripeWidth, outerMax.y - 5f),
                        MsrImGuiStyle.ToU32(stripeCol), 2f);
                }
                if (splitOpen)
                {
                    dl.ChannelsMerge();
                    splitOpen = false;
                }

                ImGui.SetCursorScreenPos(new Vector2(outerStart.x, outerMax.y));
                ImGui.Dummy(Vector2.zero);
            }
            finally
            {
                if (groupOpen) ImGui.EndGroup();
                if (splitOpen) dl.ChannelsMerge();
                _framedCardDepth = Math.Max(0, _framedCardDepth - 1);
                ImGui.PopID();
            }
        }

        /// <summary>
        /// Section header with a colored title, muted inline summary, and a right-aligned tooltipped pill badge.
        /// </summary>
        public static void BadgedSectionHeader(
            string title,
            string summaryText,
            string rightBadge,
            Vector4 rightBadgeCol,
            string badgeTooltip,
            Vector4 titleCol)
        {
            float avail = ImGui.GetContentRegionAvail().x;
            float badgeW = MeasureBadgeWidth(rightBadge);
            float rightW = badgeW + 4f;
            float titleBudget = Mathf.Max(80f, avail - rightW - 12f);

            string fullLeft = string.IsNullOrEmpty(summaryText) ? title : $"{title}  ·  {summaryText}";
            if (!string.IsNullOrEmpty(summaryText) && ImGui.CalcTextSize(fullLeft).x <= titleBudget)
            {
                TextColored(titleCol, title);
                ImGui.SameLine(0f, 0f);
                TextColored(MsrImGuiStyle.TextMuted, $"  ·  {summaryText}");
            }
            else
            {
                TextColored(titleCol, TruncateToWidth(fullLeft, titleBudget));
            }

            ImGui.SameLine();
            AlignRight(rightW, minGap: 8f);
            Badge(rightBadge, rightBadgeCol);
            if (ImGui.IsItemHovered() && MsrUiRuntime.CursorVisible && !string.IsNullOrEmpty(badgeTooltip))
                SetHoverHint(badgeTooltip, MsrHintTone.Info, rightBadge);

            ImGui.Separator();
        }

        /// <summary>
        /// Horizontal multi-stage vector pipeline stepper (e.g. 4-Phase R&amp;D Pipeline, future AI Model Training stages).
        /// Safe to draw inside FramedCard or InfoBox (uses ImDrawList primitives, no ImGui tables).
        /// </summary>
        public static void PipelineStepper(string id, params MsrPipelineStep[] steps)
        {
            if (steps == null || steps.Length == 0) return;

            ImGui.PushID(id);
            float availW = ImGui.GetContentRegionAvail().x;
            float gap = 14f;
            float stepW = Mathf.Max(82f, Mathf.Floor((availW - gap * (steps.Length - 1)) / steps.Length));
            float lineH = LineHeight;
            bool anySub = false;
            for (int i = 0; i < steps.Length; i++)
            {
                if (!string.IsNullOrEmpty(steps[i].Subtitle))
                {
                    anySub = true;
                    break;
                }
            }
            float stepH = Mathf.Ceil(anySub ? (lineH * 2f + 16f) : (lineH + 14f));
            Vector2 rowOrigin = ImGui.GetCursorScreenPos();
            ImDrawListPtr dl = ImGui.GetWindowDrawList();

            for (int i = 0; i < steps.Length; i++)
            {
                MsrPipelineStep s = steps[i];
                Vector2 p0 = new Vector2(rowOrigin.x + i * (stepW + gap), rowOrigin.y);
                Vector2 p1 = p0 + new Vector2(stepW, stepH);

                // Connector arrow between previous step and this step
                if (i > 0)
                {
                    float midY = p0.y + stepH * 0.5f;
                    float x0 = p0.x - gap + 2f;
                    float x1 = p0.x - 2f;
                    bool litLink = steps[i - 1].State == MsrPipelineStepState.Done;
                    uint linkCol = MsrImGuiStyle.ToU32(litLink ? MsrImGuiStyle.StatusOk : MsrImGuiStyle.Border);
                    dl.AddLine(new Vector2(x0, midY), new Vector2(x1 - 3f, midY), linkCol, litLink ? 2f : 1.2f);
                    dl.AddTriangleFilled(
                        new Vector2(x1, midY),
                        new Vector2(x1 - 4.5f, midY - 3.5f),
                        new Vector2(x1 - 4.5f, midY + 3.5f),
                        linkCol);
                }

                Vector4 accent;
                Vector4 bg;
                Vector4 titleCol;
                float bdrThick = 1f;
                switch (s.State)
                {
                    case MsrPipelineStepState.Done:
                        accent = MsrImGuiStyle.StatusOk;
                        bg = new Vector4(accent.x, accent.y, accent.z, 0.14f);
                        titleCol = MsrImGuiStyle.StatusOk;
                        break;
                    case MsrPipelineStepState.Active:
                        accent = MsrImGuiStyle.AccentOrange;
                        bg = new Vector4(accent.x, accent.y, accent.z, 0.22f);
                        titleCol = MsrImGuiStyle.TextPrimary;
                        bdrThick = 1.6f;
                        break;
                    case MsrPipelineStepState.Error:
                        accent = MsrImGuiStyle.StatusErr;
                        bg = new Vector4(accent.x, accent.y, accent.z, 0.22f);
                        titleCol = MsrImGuiStyle.StatusErr;
                        bdrThick = 1.6f;
                        break;
                    default:
                        accent = MsrImGuiStyle.BorderSubtle;
                        bg = MsrImGuiStyle.ChildBg;
                        titleCol = MsrImGuiStyle.TextMuted;
                        break;
                }

                dl.AddRectFilled(p0, p1, MsrImGuiStyle.ToU32(bg), 5f);
                dl.AddRect(p0, p1, MsrImGuiStyle.ToU32(accent), 5f, bdrThick);

                // Top-left status indicator dot
                Vector2 dotCenter = new Vector2(p0.x + 11f, p0.y + 7f + lineH * 0.5f);
                Vector4 dotCol = s.State == MsrPipelineStepState.Pending ? MsrImGuiStyle.StatusOff : accent;
                dl.AddCircleFilled(dotCenter, 4f, MsrImGuiStyle.ToU32(dotCol), 12);

                float txtBudget = Mathf.Max(32f, stepW - 26f);
                string titleStr = s.State == MsrPipelineStepState.Done ? $"{s.Label} [OK]" : (s.Label ?? string.Empty);
                dl.AddText(new Vector2(p0.x + 21f, p0.y + 7f), MsrImGuiStyle.ToU32(titleCol), TruncateToWidth(titleStr, txtBudget));

                if (anySub && !string.IsNullOrEmpty(s.Subtitle))
                {
                    Vector4 subCol = s.State == MsrPipelineStepState.Error ? MsrImGuiStyle.StatusErr
                                   : s.State == MsrPipelineStepState.Active ? MsrImGuiStyle.AccentCyan
                                   : MsrImGuiStyle.TextMuted;
                    dl.AddText(new Vector2(p0.x + 21f, p0.y + 9f + lineH), MsrImGuiStyle.ToU32(subCol), TruncateToWidth(s.Subtitle, txtBudget));
                }

                ImGui.SetCursorScreenPos(p0);
                ImGui.InvisibleButton($"##step_{i}", new Vector2(stepW, stepH));
                if (!string.IsNullOrEmpty(s.Tooltip) && ImGui.IsItemHovered())
                    SetHoverHint(s.Tooltip, MsrHintTone.Info, s.Label);
            }

            ImGui.SetCursorScreenPos(new Vector2(rowOrigin.x, rowOrigin.y + stepH));
            ImGui.Dummy(Vector2.zero);
            ImGui.PopID();
        }

        /// <summary>
        /// Crash-safe custom collapsible bucket header with left accent stripe and right summary.
        /// Toggles <paramref name="isCollapsed"/> on click and returns true when expanded.
        /// </summary>
        public static bool CollapsibleGroupHeader(
            string id,
            string title,
            string rightSummary,
            Vector4 accent,
            ref bool isCollapsed,
            bool highlightWhenCollapsed = false,
            float widthOverride = 0f,
            float heightOverride = 0f)
        {
            ImGui.PushID(id);
            float w = widthOverride > 0f ? widthOverride : ImGui.GetContentRegionAvail().x;
            float lineH = LineHeight;
            float h = heightOverride > 0f ? heightOverride : Mathf.Ceil(lineH + 10f);
            Vector2 pos = ImGui.GetCursorScreenPos();

            bool clicked = ImGui.InvisibleButton("##CollapsibleHdr", new Vector2(w, h));
            bool hovered = ImGui.IsItemHovered();

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            Vector4 bg = hovered ? MsrImGuiStyle.CardHoverBg : MsrImGuiStyle.ChildBg;
            Vector4 bdr = (isCollapsed && highlightWhenCollapsed) ? MsrImGuiStyle.AccentOrange
                        : hovered ? accent
                        : MsrImGuiStyle.BorderSubtle;

            dl.AddRectFilled(pos, pos + new Vector2(w, h), MsrImGuiStyle.ToU32(bg), 4f);
            dl.AddRect(pos, pos + new Vector2(w, h), MsrImGuiStyle.ToU32(bdr), 4f, (isCollapsed && highlightWhenCollapsed) ? 1.5f : 1f);
            dl.AddRectFilled(pos + new Vector2(1f, 3f), pos + new Vector2(4.5f, h - 3f), MsrImGuiStyle.ToU32(accent), 2f);

            string rightTxt = rightSummary ?? string.Empty;
            float rightW = string.IsNullOrEmpty(rightTxt) ? 0f : ImGui.CalcTextSize(rightTxt).x;
            float ty = pos.y + Mathf.Floor((h - lineH) * 0.5f);
            string leftRaw = $"{(isCollapsed ? ">" : "v")}  {title}";
            float leftBudget = Mathf.Max(40f, w - 24f - (rightW > 0f ? rightW + 8f : 0f));
            dl.AddText(new Vector2(pos.x + 10f, ty), MsrImGuiStyle.ToU32(accent), TruncateToWidth(leftRaw, leftBudget));
            if (rightW > 0f)
                dl.AddText(new Vector2(pos.x + w - rightW - 8f, ty), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted), rightTxt);
            ImGui.PopID();

            if (clicked)
                isCollapsed = !isCollapsed;

            return !isCollapsed;
        }
    }

    internal enum MsrPipelineStepState
    {
        Pending = 0,
        Active  = 1,
        Done    = 2,
        Error   = 3
    }

    internal readonly struct MsrPipelineStep
    {
        public readonly string Label;
        public readonly string Subtitle;
        public readonly MsrPipelineStepState State;
        public readonly string Tooltip;

        public MsrPipelineStep(string label, MsrPipelineStepState state, string subtitle = null, string tooltip = null)
        {
            Label = label ?? string.Empty;
            State = state;
            Subtitle = subtitle ?? string.Empty;
            Tooltip = tooltip ?? string.Empty;
        }
    }

    /// <summary>
    /// Timed single-line status banner replacing ad-hoc feedback string + expiration timestamp pairs.
    /// </summary>
    internal struct MsrTimedBanner
    {
        private string _text;
        private float _expireTime;
        private Vector4 _color;
        private bool _hasColor;

        public bool IsActive => !string.IsNullOrEmpty(_text) && MsrUiRuntime.UnscaledTime < _expireTime;
        public string Text => IsActive ? _text : string.Empty;

        public void Show(string message, float durationSec = 4.5f, Vector4? color = null)
        {
            _text = message ?? string.Empty;
            _expireTime = MsrUiRuntime.UnscaledTime + Mathf.Max(0.1f, durationSec);
            _color = color ?? MsrImGuiStyle.AccentCyan;
            _hasColor = true;
        }

        public void Clear()
        {
            _text = string.Empty;
            _expireTime = 0f;
        }

        public bool Draw(bool sameLine = false, bool spacingBefore = false, bool spacingAfter = false, bool ellipsis = false)
        {
            if (!IsActive) return false;
            if (sameLine) ImGui.SameLine();
            else if (spacingBefore) ImGui.Spacing();

            Vector4 col = _hasColor ? _color : MsrImGuiStyle.AccentCyan;
            if (ellipsis)
                MsrImGuiWidgets.TextEllipsis(col, _text);
            else
                MsrImGuiWidgets.TextColored(col, _text);

            if (spacingAfter) ImGui.Spacing();
            return true;
        }
    }

    /// <summary>
    /// Shared inline rename controller handling keyboard focus, Enter submission, Save/Cancel buttons, and hints.
    /// </summary>
    internal sealed class MsrInlineRenameState
    {
        private string _activeKey;
        private string _buffer = string.Empty;
        private bool _focusPending;

        public bool IsActive => !string.IsNullOrEmpty(_activeKey);

        public bool IsEditing(string key)
        {
            return !string.IsNullOrEmpty(key) && string.Equals(_activeKey, key, StringComparison.Ordinal);
        }

        public void Begin(string key, string initialText)
        {
            if (string.IsNullOrEmpty(key)) return;
            _activeKey = key;
            _buffer = initialText ?? string.Empty;
            _focusPending = true;
        }

        public void Cancel()
        {
            _activeKey = null;
            _buffer = string.Empty;
            _focusPending = false;
        }

        public bool DrawBar(
            string id,
            string promptLabel,
            Vector4 promptColor,
            uint maxLen,
            float availW,
            bool viewOnly,
            string hintText,
            out string committedValue)
        {
            if (viewOnly)
            {
                Cancel();
                committedValue = null;
                return false;
            }

            committedValue = null;
            bool committed = false;

            ImGui.PushID(id);
            MsrImGuiWidgets.TextColored(promptColor, promptLabel);
            ImGui.SameLine();
            if (_focusPending)
            {
                ImGui.SetKeyboardFocusHere();
                _focusPending = false;
            }

            float inputW = Mathf.Clamp(MsrImGuiWidgets.LineHeight * 16f, 220f, Mathf.Max(220f, availW - 240f));
            ImGui.SetNextItemWidth(inputW);
            bool enterSave = ImGui.InputText("##RenameInput", ref _buffer, maxLen, ImGuiInputTextFlags.EnterReturnsTrue);

            ImGui.SameLine();
            bool saveClicked = MsrImGuiWidgets.ControlButton("Save##RenameSave", MsrImGuiStyle.ToneOk, viewOnly);

            ImGui.SameLine();
            bool cancelClicked = MsrImGuiWidgets.Button("Cancel##RenameCancel", MsrImGuiStyle.ToneDark);

            if (!string.IsNullOrEmpty(hintText))
            {
                ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + Mathf.Max(80f, availW));
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, hintText);
                ImGui.PopTextWrapPos();
            }

            if (cancelClicked)
            {
                Cancel();
            }
            else if (saveClicked || enterSave)
            {
                committedValue = _buffer;
                committed = true;
                Cancel();
            }

            ImGui.PopID();
            return committed;
        }
    }

    /// <summary>
    /// Timeout-guarded two-step confirmation state for destructive actions (Research wipe, Contract terminate, etc.).
    /// </summary>
    internal struct MsrInlineConfirmState
    {
        private bool _armed;
        private int _targetId;
        private float _expireTime;

        public bool IsActive => _armed && MsrUiRuntime.UnscaledTime <= _expireTime;

        public bool IsPending(int targetId) => IsActive && _targetId == targetId;

        public void Arm(int targetId, float timeoutSec = 6f)
        {
            _armed = true;
            _targetId = targetId;
            _expireTime = MsrUiRuntime.UnscaledTime + Mathf.Max(0.5f, timeoutSec);
        }

        public void Clear()
        {
            _armed = false;
            _targetId = 0;
            _expireTime = 0f;
        }

        public void TickExpiry()
        {
            if (_armed && MsrUiRuntime.UnscaledTime > _expireTime)
                Clear();
        }
    }

    /// <summary>
    /// Safe <see cref="IDisposable"/> wrapper around RG.ImGui's native <see cref="ImGuiListClipperPtr"/>
    /// isolating all <c>unsafe</c> pointer construction and cleanup (<c>End</c> + <c>ImGuiListClipper_destroy</c>).
    /// </summary>
    internal unsafe struct MsrListClipper : IDisposable
    {
        private ImGuiListClipperPtr _clipper;
        private bool _allocated;

        public int DisplayStart => _allocated ? _clipper.DisplayStart : 0;
        public int DisplayEnd => _allocated ? _clipper.DisplayEnd : 0;

        public static MsrListClipper Begin(int itemCount, float itemHeight = -1f)
        {
            if (itemCount <= 0)
                return default;

            var c = new MsrListClipper
            {
                _clipper = new ImGuiListClipperPtr(ImGuiNative.ImGuiListClipper_ImGuiListClipper()),
                _allocated = true
            };
            c._clipper.Begin(itemCount, itemHeight);
            return c;
        }

        public bool Step() => _allocated && _clipper.Step();

        public void Dispose()
        {
            if (!_allocated) return;
            _allocated = false;
            _clipper.End();
            _clipper.ImGuiListClipper_destroy();
        }
    }
}
