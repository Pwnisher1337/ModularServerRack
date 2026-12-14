using System;
using System.Collections.Generic;
using ImGuiNET;
using UnityEngine;

namespace ModularServerRack.UI
{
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

        /// <summary>
        /// Crash-safe replacement for ImGui.SetTooltip (uses TextUnformatted so '%' never triggers C vsprintf).
        /// </summary>
        public static void ShowTooltip(string text)
        {
            if (string.IsNullOrEmpty(text) || !Cursor.visible) return;
            ImGui.BeginTooltip();
            ImGui.TextUnformatted(text);
            ImGui.EndTooltip();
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

            dl.ChannelsSplit(2);
            dl.ChannelsSetCurrent(1);

            ImGui.SetCursorScreenPos(outerStart + new Vector2(padL, padY));
            ImGui.BeginGroup();
            // CRITICAL: PushTextWrapPos expects WINDOW-LOCAL X (NOT screen-space outerStart.x!)
            float wrapLocalX = ImGui.GetCursorPosX() + Mathf.Max(80f, totalW - padL - padR);
            ImGui.PushTextWrapPos(wrapLocalX);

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
            ImGui.EndGroup();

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

            ImGui.SetCursorScreenPos(new Vector2(outerStart.x, outerMax.y));
            ImGui.Dummy(Vector2.zero);
            ImGui.PopID();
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
            Action drawHoverTooltip = null)
        {
            ImGui.PushID(id);
            float lineH = LineHeight;
            float w = ImGui.GetContentRegionAvail().x;
            float h = Mathf.Ceil(lineH * 2f + 16f);
            Vector2 pos = ImGui.GetCursorScreenPos();

            bool clicked = ImGui.InvisibleButton("##CardBtn", new Vector2(w, h));
            bool hovered = ImGui.IsItemHovered();

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            Vector4 bg = selected ? MsrImGuiStyle.CardSelectedBg
                       : hovered ? MsrImGuiStyle.CardHoverBg
                       : MsrImGuiStyle.CardBg;
            Vector4 bdr = selected ? MsrImGuiStyle.AccentOrange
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

            if (hovered && drawHoverTooltip != null && Cursor.visible)
                drawHoverTooltip();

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

            // Colored fill
            float fillW = Mathf.Round((w - 2f) * clamped);
            if (fillW >= 3f)
            {
                dl.AddRectFilled(
                    pos + new Vector2(1f, 1f),
                    new Vector2(pos.x + 1f + fillW, max.y - 1f),
                    MsrImGuiStyle.WithAlpha(fillColor, 0.78f), 3f);
            }

            // Centered crisp label with subtle dark drop-shadow, guaranteed clamped inside bar bounds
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
    }
}
