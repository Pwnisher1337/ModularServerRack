using System.Collections.Generic;
using ImGuiNET;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Content components for tab bodies (Phase 2 of the UI clean-up). Each one has a single job,
    /// so a screen reads as: <b>state</b> (<see cref="StatusPill"/>), <b>metadata</b> (<see cref="Tag"/>, quiet),
    /// <b>numbers</b> (<see cref="StatTile"/>, <see cref="Meter"/>, <see cref="Prop(string,string)"/>) and
    /// <b>messages</b> (<see cref="Callout"/>, <see cref="EmptyState"/>, <see cref="Hint"/>).
    /// <para>
    /// Rules: allocation-free per frame (callers pass ready strings; only hover hints build text, and only while
    /// hovered); no floating tooltips (secondary detail goes to the hover-hint bar); safe to nest inside InfoBox /
    /// FramedCard (no ChannelsSplit; backgrounds that need content height use last frame's measured height).
    /// </para>
    /// </summary>
    internal static partial class MsrKit
    {
        private static float LineH => MsrImGuiWidgets.LineHeight;
        private static uint U32(Vector4 c) => MsrImGuiStyle.ToU32(c);

        // Heights of boxes measured last frame (Callout), keyed by ImGui id.
        private static readonly Dictionary<uint, float> _boxHeights = new Dictionary<uint, float>(64);

        // =====================================================================
        // HELPERS
        // =====================================================================

        /// <summary>Ok below <paramref name="warnAt"/>, Warn below <paramref name="dangerAt"/>, Danger above.</summary>
        public static MsrTone ToneForFraction(float fraction, float warnAt = 0.80f, float dangerAt = 0.95f)
        {
            return fraction >= dangerAt ? MsrTone.Danger : fraction >= warnAt ? MsrTone.Warn : MsrTone.Ok;
        }

        /// <summary>Routes <paramref name="text"/> to the hover-hint bar when the last item is hovered.</summary>
        public static void ItemHint(string text, MsrHintTone tone = MsrHintTone.Info, string tag = null)
        {
            if (!string.IsNullOrEmpty(text) && ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint(text, tone, tag);
        }

        /// <summary>Muted helper paragraph that wraps at the content edge ('%'-safe, unlike TextWrapped).</summary>
        public static void Hint(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            ImGui.PushStyleColor(ImGuiCol.Text, MsrImGuiStyle.TextMuted);
            ImGui.PushTextWrapPos(0f);
            ImGui.TextUnformatted(text);
            ImGui.PopTextWrapPos();
            ImGui.PopStyleColor();
        }

        /// <summary>Quiet section label (muted caps text, no rule underneath) with an optional right-aligned note.</summary>
        public static void SectionLabel(string title, string rightNote = null)
        {
            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space1));
            float avail = ImGui.GetContentRegionAvail().x;
            float noteW = string.IsNullOrEmpty(rightNote) ? 0f : ImGui.CalcTextSize(rightNote).x;
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted,
                MsrImGuiWidgets.TruncateToWidth(title, Mathf.Max(40f, avail - noteW - MsrImGuiStyle.Space3)));
            if (noteW > 0f && avail > noteW + 60f)
            {
                ImGui.SameLine();
                MsrImGuiWidgets.AlignRight(noteW, minGap: MsrImGuiStyle.Space2);
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, rightNote);
            }
        }

        // =====================================================================
        // STATUS PILL: the one place colour means "state"
        // =====================================================================
        private const float PillPadX = 8f;
        private const float PillPadY = 2f;
        private const float PillDotR = 3f;
        private const float PillDotGap = 6f;

        public static float PillHeight => Mathf.Ceil(LineH + PillPadY * 2f);

        public static float MeasureStatusPill(string text)
        {
            return Mathf.Ceil(PillPadX * 2f + PillDotR * 2f + PillDotGap + ImGui.CalcTextSize(text ?? string.Empty).x);
        }

        /// <summary>State of an entity (RUNNING, SLA RISK, OFFLINE): tinted pill with a status dot.</summary>
        public static void StatusPill(string text, MsrTone tone) => StatusPill(text, MsrImGuiStyle.ToneColor(tone));

        public static void StatusPill(string text, Vector4 color)
        {
            if (text == null) text = string.Empty;
            float w = MeasureStatusPill(text);
            float h = PillHeight;
            Vector2 p = ImGui.GetCursorScreenPos();
            ImDrawListPtr dl = ImGui.GetWindowDrawList();

            dl.AddRectFilled(p, p + new Vector2(w, h), MsrImGuiStyle.WithAlpha(color, 0.16f), h * 0.5f);
            dl.AddCircleFilled(new Vector2(p.x + PillPadX + PillDotR, p.y + h * 0.5f), PillDotR, U32(color), 10);
            Vector4 txt = Vector4.Lerp(color, MsrImGuiStyle.TextPrimary, 0.30f);
            dl.AddText(new Vector2(p.x + PillPadX + PillDotR * 2f + PillDotGap, p.y + PillPadY), U32(txt), text);
            ImGui.Dummy(new Vector2(w, h));
        }

        // =====================================================================
        // TAG: quiet metadata (tier, size, schedule, VLAN...)
        // =====================================================================
        private const float TagPadX = 6f;
        private const float TagPadY = 2f;

        public static float MeasureTag(string text)
        {
            return Mathf.Ceil(TagPadX * 2f + ImGui.CalcTextSize(text ?? string.Empty).x);
        }

        /// <summary>
        /// Metadata tag. Neutral by default (grey text on a faint fill); a tone only tints the text, so a row of
        /// tags stays calm and the status pill keeps the attention. <paramref name="clickable"/> adds a hover state
        /// and returns true on click. <paramref name="hint"/> goes to the hover-hint bar.
        /// </summary>
        public static bool Tag(string text, MsrTone tone = MsrTone.Neutral, string hint = null, bool clickable = false)
        {
            Vector4 col = tone == MsrTone.Neutral ? MsrImGuiStyle.TextSecondary : MsrImGuiStyle.ToneColor(tone);
            return Tag(text, col, hint, clickable);
        }

        public static bool Tag(string text, Vector4 textColor, string hint = null, bool clickable = false, float minWidth = 0f)
        {
            if (text == null) text = string.Empty;
            float w = Mathf.Max(MeasureTag(text), minWidth);
            float h = PillHeight;
            Vector2 p = ImGui.GetCursorScreenPos();

            bool clicked = false;
            bool hovered;
            if (clickable)
            {
                ImGui.PushID(text);
                clicked = ImGui.InvisibleButton("##tag", new Vector2(w, h));
                ImGui.PopID();
                hovered = ImGui.IsItemHovered();
            }
            else
            {
                ImGui.Dummy(new Vector2(w, h));
                hovered = false;
            }

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            dl.AddRectFilled(p, p + new Vector2(w, h), U32(hovered ? MsrImGuiStyle.FrameBgHover : MsrImGuiStyle.FrameBg), MsrImGuiStyle.RadiusSm);
            if (clickable)
                dl.AddRect(p, p + new Vector2(w, h), MsrImGuiStyle.WithAlpha(textColor, hovered ? 0.70f : 0.28f), MsrImGuiStyle.RadiusSm, 1f);
            float tx = minWidth > 0f ? p.x + Mathf.Floor((w - ImGui.CalcTextSize(text).x) * 0.5f) : p.x + TagPadX;
            dl.AddText(new Vector2(tx, p.y + TagPadY), U32(hovered ? MsrImGuiStyle.TextPrimary : textColor), text);

            if (hint != null && ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint(hint, MsrHintTone.Info, null);
            return clicked;
        }

        // =====================================================================
        // TAG ROW: wraps onto a new line instead of running off the panel
        // =====================================================================
        private static float _tagRowMaxX;
        private static float _tagRowGap;
        private static bool _tagRowFirst;

        /// <summary>Starts a wrapping row. Not nestable.</summary>
        public static void BeginTagRow(float gap = MsrImGuiStyle.Space1)
        {
            _tagRowMaxX = ImGui.GetCursorScreenPos().x + ImGui.GetContentRegionAvail().x;
            _tagRowGap = gap;
            _tagRowFirst = true;
            ImGui.BeginGroup();
        }

        /// <summary>Call before drawing any item of <paramref name="width"/> into the row (custom pills included).</summary>
        public static void TagRowNext(float width)
        {
            if (_tagRowFirst)
            {
                _tagRowFirst = false;
                return;
            }
            float x = ImGui.GetItemRectMax().x + _tagRowGap;
            if (x + width <= _tagRowMaxX)
                ImGui.SameLine(0f, _tagRowGap);
        }

        public static bool RowTag(string text, MsrTone tone = MsrTone.Neutral, string hint = null, bool clickable = false)
        {
            TagRowNext(MeasureTag(text));
            return Tag(text, tone, hint, clickable);
        }

        public static bool RowTag(string text, Vector4 textColor, string hint = null, bool clickable = false)
        {
            TagRowNext(MeasureTag(text));
            return Tag(text, textColor, hint, clickable);
        }

        public static void RowPill(string text, MsrTone tone)
        {
            TagRowNext(MeasureStatusPill(text));
            StatusPill(text, tone);
        }

        /// <summary>Plain muted text inside a tag row (e.g. the client name at the end).</summary>
        public static void RowText(string text, Vector4 color)
        {
            if (string.IsNullOrEmpty(text)) return;
            float w = ImGui.CalcTextSize(text).x;
            TagRowNext(w);
            Vector2 p = ImGui.GetCursorScreenPos();
            float h = PillHeight;
            ImGui.Dummy(new Vector2(w, h));
            ImGui.GetWindowDrawList().AddText(new Vector2(p.x, p.y + PillPadY), U32(color), text);
        }

        public static void EndTagRow()
        {
            ImGui.EndGroup();
        }

        // =====================================================================
        // METER: label + value over a thin bar (bar is never the label's background)
        // =====================================================================
        private const float MeterTrackH = 5f;

        public static float MeterHeight => Mathf.Ceil(LineH + 3f + MeterTrackH);

        /// <summary>
        /// Two-line meter: muted label left, value right, thin bar underneath. Width 0 = available width.
        /// </summary>
        public static void Meter(string label, float fraction, string valueText, MsrTone tone, float width = 0f, string hint = null)
        {
            float w = width > 0f ? width : ImGui.GetContentRegionAvail().x;
            Vector2 p = ImGui.GetCursorScreenPos();
            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            float lh = LineH;

            float valW = string.IsNullOrEmpty(valueText) ? 0f : ImGui.CalcTextSize(valueText).x;
            if (!string.IsNullOrEmpty(label))
                dl.AddText(p, U32(MsrImGuiStyle.TextMuted), MsrImGuiWidgets.TruncateToWidth(label, Mathf.Max(20f, w - valW - MsrImGuiStyle.Space2)));
            if (valW > 0f)
                dl.AddText(new Vector2(p.x + w - valW, p.y), U32(MsrImGuiStyle.TextPrimary), valueText);

            DrawTrack(dl, new Vector2(p.x, p.y + lh + 3f), w, MeterTrackH, fraction, MsrImGuiStyle.ToneColor(tone));
            ImGui.Dummy(new Vector2(w, MeterHeight));
            if (hint != null && ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint(hint, MsrHintTone.Metric, null);
        }

        /// <summary>Bare bar centred on a text line, for table cells and property rows.</summary>
        public static void MeterBar(float fraction, MsrTone tone, float width = 0f, float height = MeterTrackH)
        {
            float w = width > 0f ? width : ImGui.GetContentRegionAvail().x;
            Vector2 p = ImGui.GetCursorScreenPos();
            float lh = LineH;
            DrawTrack(ImGui.GetWindowDrawList(), new Vector2(p.x, p.y + Mathf.Floor((lh - height) * 0.5f)), w, height, fraction, MsrImGuiStyle.ToneColor(tone));
            ImGui.Dummy(new Vector2(w, lh));
        }

        private static void DrawTrack(ImDrawListPtr dl, Vector2 p, float w, float h, float fraction, Vector4 color)
        {
            float r = h * 0.5f;
            dl.AddRectFilled(p, p + new Vector2(w, h), U32(MsrImGuiStyle.FrameBg), r);
            float fillW = Mathf.Round(w * Mathf.Clamp01(fraction));
            if (fillW >= 2f)
                dl.AddRectFilled(p, p + new Vector2(fillW, h), MsrImGuiStyle.WithAlpha(color, 0.90f), r);
        }

        // =====================================================================
        // STAT TILE: one number with its label (smaller sibling of the KPI cards)
        // =====================================================================

        /// <summary>Width of each tile when <paramref name="count"/> tiles share the available width.</summary>
        public static float TileWidth(int count, float gap = MsrImGuiStyle.Space2)
        {
            if (count < 1) count = 1;
            return Mathf.Max(90f, Mathf.Floor((ImGui.GetContentRegionAvail().x - gap * (count - 1)) / count));
        }

        public static float StatTileHeight(bool compact)
        {
            float valH = MsrImGuiWidgets.MeasureText("0", MsrImGuiStyle.TypeMetric).y;
            float pad = compact ? MsrImGuiStyle.Space2 : MsrImGuiStyle.Space3 - 2f;
            return Mathf.Ceil(compact
                ? pad * 2f + valH
                : pad * 2f + LineH + 2f + valH + 2f + LineH);
        }

        /// <summary>
        /// Number tile. Full: label / large value / detail. Compact: label left, value right, one row.
        /// Value drops to normal size (truncated) when the large size would not fit. Hover shows the full text
        /// in the hint bar. Returns true when clicked (only if <paramref name="clickable"/>).
        /// </summary>
        public static bool StatTile(string label, string value, string detail, MsrTone tone, float width,
            bool compact = false, bool clickable = false, bool selected = false)
        {
            if (label == null) label = string.Empty;
            if (value == null) value = string.Empty;
            float w = width > 0f ? width : ImGui.GetContentRegionAvail().x;
            float h = StatTileHeight(compact);
            float lh = LineH;
            float valH = MsrImGuiWidgets.MeasureText("0", MsrImGuiStyle.TypeMetric).y;
            float pad = compact ? MsrImGuiStyle.Space2 : MsrImGuiStyle.Space3 - 2f;
            Vector2 p = ImGui.GetCursorScreenPos();

            bool clicked = false;
            bool hovered;
            if (clickable)
            {
                ImGui.PushID(label);
                clicked = ImGui.InvisibleButton("##tile", new Vector2(w, h));
                ImGui.PopID();
                hovered = ImGui.IsItemHovered();
            }
            else
            {
                ImGui.Dummy(new Vector2(w, h));
                hovered = false;
            }

            Vector4 accent = MsrImGuiStyle.ToneColor(tone);
            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            Vector2 max = p + new Vector2(w, h);
            Vector4 bg = selected ? MsrImGuiStyle.CardSelectedBg : hovered ? MsrImGuiStyle.CardHoverBg : MsrImGuiStyle.CardBg;
            dl.AddRectFilled(p, max, U32(bg), MsrImGuiStyle.RadiusMd);
            dl.AddRect(p, max, selected ? MsrImGuiStyle.WithAlpha(MsrImGuiStyle.AccentOrange, 0.9f)
                             : hovered ? MsrImGuiStyle.WithAlpha(accent, 0.8f)
                             : U32(MsrImGuiStyle.BorderSubtle), MsrImGuiStyle.RadiusMd, 1f);
            dl.AddRectFilled(p + new Vector2(1f, pad), new Vector2(p.x + 1f + MsrImGuiStyle.StripeWidth - 1f, max.y - pad), U32(accent), 2f);

            float x = p.x + MsrImGuiStyle.StripeWidth + MsrImGuiStyle.Space2 + 2f;
            float inner = w - (x - p.x) - MsrImGuiStyle.Space2;
            float bigW = MsrImGuiWidgets.MeasureText(value, MsrImGuiStyle.TypeMetric).x;

            if (compact)
            {
                bool big = bigW <= inner * 0.6f;
                float valW = big ? bigW : Mathf.Min(ImGui.CalcTextSize(value).x, inner * 0.6f);
                float labelY = p.y + Mathf.Floor((h - lh) * 0.5f);
                dl.AddText(new Vector2(x, labelY), U32(MsrImGuiStyle.TextMuted),
                    MsrImGuiWidgets.TruncateToWidth(label, Mathf.Max(20f, inner - valW - MsrImGuiStyle.Space2)));
                float vx = p.x + w - MsrImGuiStyle.Space2 - 2f - valW;
                if (big)
                    MsrImGuiWidgets.DrawTextScaled(dl, new Vector2(vx, p.y + pad), MsrImGuiStyle.TextPrimary, value, MsrImGuiStyle.TypeMetric);
                else
                    dl.AddText(new Vector2(vx, labelY), U32(MsrImGuiStyle.TextPrimary), MsrImGuiWidgets.TruncateToWidth(value, valW));
            }
            else
            {
                float y = p.y + pad;
                dl.AddText(new Vector2(x, y), U32(MsrImGuiStyle.TextMuted), MsrImGuiWidgets.TruncateToWidth(label, inner));
                y += lh + 2f;
                if (bigW <= inner)
                    MsrImGuiWidgets.DrawTextScaled(dl, new Vector2(x, y), MsrImGuiStyle.TextPrimary, value, MsrImGuiStyle.TypeMetric);
                else
                    dl.AddText(new Vector2(x, y + Mathf.Floor((valH - lh) * 0.5f)), U32(MsrImGuiStyle.TextPrimary), MsrImGuiWidgets.TruncateToWidth(value, inner));
                y += valH + 2f;
                if (!string.IsNullOrEmpty(detail))
                    dl.AddText(new Vector2(x, y), U32(MsrImGuiStyle.TextSecondary), MsrImGuiWidgets.TruncateToWidth(detail, inner));
            }

            if (ImGui.IsItemHovered())
            {
                MsrImGuiWidgets.SetHoverHint(string.IsNullOrEmpty(detail) || compact
                    ? $"{label}: {value}"
                    : $"{label}: {value} · {detail}", MsrHintTone.Metric, null);
            }
            return clicked;
        }

        // =====================================================================
        // PROPERTY GRID: label/value rows with no table chrome
        // =====================================================================
        private static bool _propsOpen;

        /// <summary>
        /// Starts a borderless grid of <paramref name="pairs"/> label/value pairs per row (1 = list, 2 = two columns).
        /// Label columns size to their content unless <paramref name="labelWidth"/> is set.
        /// Call <see cref="EndProps"/> only when this returns true.
        /// </summary>
        public static bool BeginProps(string id, int pairs = 1, float labelWidth = 0f)
        {
            if (pairs < 1) pairs = 1;
            ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, new Vector2(pairs > 1 ? MsrImGuiStyle.Space3 : MsrImGuiStyle.Space2, 3f));
            if (!ImGui.BeginTable(id, pairs * 2, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.NoPadOuterX))
            {
                ImGui.PopStyleVar();
                return false;
            }
            _propsOpen = true;
            for (int i = 0; i < pairs; i++)
            {
                if (labelWidth > 0f)
                    ImGui.TableSetupColumn("##k", ImGuiTableColumnFlags.WidthFixed, labelWidth);
                else
                    ImGui.TableSetupColumn("##k", ImGuiTableColumnFlags.WidthFixed);
                ImGui.TableSetupColumn("##v", ImGuiTableColumnFlags.WidthStretch, 1f);
            }
            return true;
        }

        public static void Prop(string label, string value) => Prop(label, value, MsrImGuiStyle.TextPrimary, null);

        public static void Prop(string label, string value, MsrTone tone, string hint = null)
        {
            Prop(label, value, tone == MsrTone.Neutral ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.ToneColor(tone), hint);
        }

        /// <summary>One label/value pair; long values truncate and show in full in the hint bar.</summary>
        public static void Prop(string label, string value, Vector4 valueColor, string hint = null)
        {
            if (!_propsOpen) return;
            ImGui.TableNextColumn();
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, label ?? string.Empty);
            ImGui.TableNextColumn();
            string v = value ?? string.Empty;
            string shown = MsrImGuiWidgets.TruncateToWidth(v, Mathf.Max(20f, ImGui.GetContentRegionAvail().x));
            MsrImGuiWidgets.TextColored(valueColor, shown);
            if (ImGui.IsItemHovered())
            {
                if (hint != null)
                    MsrImGuiWidgets.SetHoverHint(hint, MsrHintTone.Info, label);
                else if (!ReferenceEquals(shown, v))
                    MsrImGuiWidgets.SetHoverHint(v, MsrHintTone.Info, label);
            }
        }

        /// <summary>Label, then value text followed by a small bar filling the rest of the cell.</summary>
        public static void PropMeter(string label, float fraction, string valueText, MsrTone tone, string hint = null)
        {
            if (!_propsOpen) return;
            ImGui.TableNextColumn();
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, label ?? string.Empty);
            ImGui.TableNextColumn();
            ImGui.BeginGroup();
            float avail = ImGui.GetContentRegionAvail().x;
            float valW = string.IsNullOrEmpty(valueText) ? 0f : ImGui.CalcTextSize(valueText).x;
            if (valW > 0f)
            {
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, valueText);
                ImGui.SameLine(0f, MsrImGuiStyle.Space2);
            }
            float barW = Mathf.Max(24f, Mathf.Min(160f, avail - valW - MsrImGuiStyle.Space2));
            MeterBar(fraction, tone, barW);
            ImGui.EndGroup();
            if (hint != null && ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint(hint, MsrHintTone.Metric, label);
        }

        public static void EndProps()
        {
            if (!_propsOpen) return;
            _propsOpen = false;
            ImGui.EndTable();
            ImGui.PopStyleVar();
        }

        /// <summary>Single "label ........ value" line across the available width (side panels, summaries).</summary>
        public static void StatRow(string label, string value, Vector4 valueColor, string hint = null)
        {
            if (value == null) value = string.Empty;
            float avail = ImGui.GetContentRegionAvail().x;
            float valW = ImGui.CalcTextSize(value).x;
            ImGui.BeginGroup();
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted,
                MsrImGuiWidgets.TruncateToWidth(label ?? string.Empty, Mathf.Max(30f, avail - valW - MsrImGuiStyle.Space3)));
            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(valW, minGap: MsrImGuiStyle.Space2);
            MsrImGuiWidgets.TextColored(valueColor, value);
            ImGui.EndGroup();
            if (hint != null && ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint(hint, MsrHintTone.Info, label);
        }

        public static void StatRow(string label, string value) => StatRow(label, value, MsrImGuiStyle.TextPrimary);

        // =====================================================================
        // ENTITY TITLE: detail-pane header line
        // =====================================================================

        /// <summary>
        /// Status pill + title at a slightly larger size, truncated to leave <paramref name="rightReserve"/> px for
        /// the caller's actions (continue with <c>ImGui.SameLine(); AlignRight(...)</c>). Hover shows
        /// <paramref name="hint"/> (or the full title when cut).
        /// </summary>
        public static void EntityTitle(string title, string statusText, Vector4 statusColor, float rightReserve = 0f, string hint = null)
        {
            if (title == null) title = string.Empty;
            const float titleScale = 1.12f;
            ImGui.BeginGroup();
            float avail = ImGui.GetContentRegionAvail().x;
            float pillW = 0f;
            float rowH = Mathf.Max(MsrImGuiWidgets.FrameHeight, MsrImGuiWidgets.MeasureText("0", titleScale).y);
            Vector2 start = ImGui.GetCursorScreenPos();

            if (!string.IsNullOrEmpty(statusText))
            {
                pillW = MeasureStatusPill(statusText) + MsrImGuiStyle.Space2;
                ImGui.SetCursorScreenPos(new Vector2(start.x, start.y + Mathf.Floor((rowH - PillHeight) * 0.5f)));
                StatusPill(statusText, statusColor);
            }

            float budget = Mathf.Max(60f, avail - pillW - rightReserve - MsrImGuiStyle.Space3);
            string shown = MsrImGuiWidgets.TruncateToWidthScaled(title, budget, titleScale);
            Vector2 tPos = new Vector2(start.x + pillW, start.y + Mathf.Floor((rowH - MsrImGuiWidgets.MeasureText("0", titleScale).y) * 0.5f));
            MsrImGuiWidgets.DrawTextScaled(ImGui.GetWindowDrawList(), tPos, MsrImGuiStyle.TextPrimary, shown, titleScale);
            ImGui.SetCursorScreenPos(start);
            ImGui.Dummy(new Vector2(pillW + MsrImGuiWidgets.MeasureText(shown, titleScale).x, rowH));
            ImGui.EndGroup();

            if (ImGui.IsItemHovered())
            {
                if (hint != null) MsrImGuiWidgets.SetHoverHint(hint, MsrHintTone.Info, null);
                else if (!ReferenceEquals(shown, title)) MsrImGuiWidgets.SetHoverHint(title, MsrHintTone.Info, null);
            }
        }

        public static void EntityTitle(string title, string statusText, MsrTone statusTone, float rightReserve = 0f, string hint = null)
        {
            EntityTitle(title, statusText, MsrImGuiStyle.ToneColor(statusTone), rightReserve, hint);
        }

        // =====================================================================
        // CALLOUT: a message the player should act on (nestable, unlike InfoBox)
        // =====================================================================

        /// <summary>
        /// Tinted message box: title, wrapped body, optional action button (returns true when clicked).
        /// Neutral/Info for guidance, Warn for "needs attention", Danger for faults. Keep it to one per area.
        /// </summary>
        public static bool Callout(string id, MsrTone tone, string title, string body, string actionLabel = null, float rightInset = 0f)
        {
            ImGui.PushID(id);
            uint key = ImGui.GetID("##callout");
            float w = ImGui.GetContentRegionAvail().x - rightInset;
            Vector2 p = ImGui.GetCursorScreenPos();
            Vector4 col = MsrImGuiStyle.ToneColor(tone);
            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            const float padL = MsrImGuiStyle.Space3 + 4f;
            const float padR = MsrImGuiStyle.Space3;
            const float padY = MsrImGuiStyle.Space2 + 2f;

            // Background from last frame's measured height (no ChannelsSplit, so it can sit inside cards)
            if (_boxHeights.TryGetValue(key, out float lastH) && lastH > 0f)
            {
                Vector2 max = p + new Vector2(w, lastH);
                dl.AddRectFilled(p, max, MsrImGuiStyle.WithAlpha(col, 0.08f), MsrImGuiStyle.RadiusMd);
                dl.AddRect(p, max, MsrImGuiStyle.WithAlpha(col, 0.30f), MsrImGuiStyle.RadiusMd, 1f);
                dl.AddRectFilled(p + new Vector2(1f, 1f), new Vector2(p.x + 4f, max.y - 1f), MsrImGuiStyle.WithAlpha(col, 0.95f), 2f);
            }

            ImGui.SetCursorScreenPos(p + new Vector2(padL, padY));
            ImGui.BeginGroup();
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + Mathf.Max(80f, w - padL - padR));
            if (!string.IsNullOrEmpty(title))
                MsrImGuiWidgets.TextColored(Vector4.Lerp(col, MsrImGuiStyle.TextPrimary, 0.45f), title);
            if (!string.IsNullOrEmpty(body))
            {
                ImGui.PushStyleColor(ImGuiCol.Text, MsrImGuiStyle.TextSecondary);
                ImGui.TextUnformatted(body);
                ImGui.PopStyleColor();
            }
            ImGui.PopTextWrapPos();

            bool clicked = false;
            if (!string.IsNullOrEmpty(actionLabel))
            {
                ImGui.Dummy(new Vector2(0f, 2f));
                clicked = MsrImGuiWidgets.Button(actionLabel, MsrImGuiStyle.ToneButton(tone));
            }
            ImGui.EndGroup();

            float h = Mathf.Ceil(ImGui.GetItemRectMax().y + padY - p.y);
            if (_boxHeights.Count > 512) _boxHeights.Clear();
            _boxHeights[key] = h;
            ImGui.SetCursorScreenPos(p);
            ImGui.Dummy(new Vector2(w, h));
            ImGui.PopID();
            return clicked;
        }

        /// <summary>One-line status banner: dot + text on a faint tint; full text goes to the hint bar when cut.</summary>
        public static void CalloutLine(MsrTone tone, string text, string hint = null)
        {
            if (text == null) text = string.Empty;
            float w = ImGui.GetContentRegionAvail().x;
            float h = Mathf.Ceil(LineH + MsrImGuiStyle.Space2 + 2f);
            Vector2 p = ImGui.GetCursorScreenPos();
            Vector4 col = MsrImGuiStyle.ToneColor(tone);
            ImDrawListPtr dl = ImGui.GetWindowDrawList();

            dl.AddRectFilled(p, p + new Vector2(w, h), MsrImGuiStyle.WithAlpha(col, 0.07f), MsrImGuiStyle.RadiusMd);
            dl.AddCircleFilled(new Vector2(p.x + MsrImGuiStyle.Space3, p.y + h * 0.5f), 3.5f, U32(col), 10);
            float tx = p.x + MsrImGuiStyle.Space3 + MsrImGuiStyle.Space3;
            string shown = MsrImGuiWidgets.TruncateToWidth(text, Mathf.Max(40f, w - (tx - p.x) - MsrImGuiStyle.Space2));
            dl.AddText(new Vector2(tx, p.y + Mathf.Floor((h - LineH) * 0.5f)), U32(MsrImGuiStyle.TextSecondary), shown);
            ImGui.Dummy(new Vector2(w, h));

            if (ImGui.IsItemHovered())
            {
                if (hint != null) MsrImGuiWidgets.SetHoverHint(hint, MsrHintTone.Info, null);
                else if (!ReferenceEquals(shown, text)) MsrImGuiWidgets.SetHoverHint(text, MsrHintTone.Info, null);
            }
        }

        /// <summary>
        /// One problem and the button that fixes it, on a single faint line. The height is the same with or without a
        /// button. <paramref name="note"/> is muted text behind the message ("+2 more"). Returns true when the button is
        /// clicked; build the hint only when <paramref name="textHovered"/> is set (a cut text already shows itself).
        /// </summary>
        public static bool ActionLine(string id, MsrTone tone, string text, string note, string actionLabel, out bool textHovered, float width = 0f)
        {
            if (text == null) text = string.Empty;
            float w = width > 0f ? width : ImGui.GetContentRegionAvail().x;
            float btnH = MsrImGuiWidgets.FrameHeight;
            float h = btnH + 6f;
            Vector2 p = ImGui.GetCursorScreenPos();
            Vector4 col = MsrImGuiStyle.ToneColor(tone);
            ImDrawListPtr dl = ImGui.GetWindowDrawList();

            dl.AddRectFilled(p, p + new Vector2(w, h), MsrImGuiStyle.WithAlpha(col, 0.10f), MsrImGuiStyle.RadiusMd);
            dl.AddCircleFilled(new Vector2(p.x + MsrImGuiStyle.Space3, p.y + h * 0.5f), 3.5f, U32(col), 10);

            bool hasBtn = !string.IsNullOrEmpty(actionLabel);
            float btnW = hasBtn ? MsrImGuiWidgets.MeasureButtonWidth(actionLabel) : 0f;
            float noteW = string.IsNullOrEmpty(note) ? 0f : ImGui.CalcTextSize(note).x + MsrImGuiStyle.Space2;
            float tx = p.x + MsrImGuiStyle.Space3 * 2f;
            float ty = p.y + Mathf.Floor((h - LineH) * 0.5f);
            float areaW = Mathf.Max(40f, w - (tx - p.x) - (hasBtn ? btnW + MsrImGuiStyle.Space3 + 3f : MsrImGuiStyle.Space2));
            string shown = MsrImGuiWidgets.TruncateToWidth(text, Mathf.Max(40f, areaW - noteW));
            dl.AddText(new Vector2(tx, ty), U32(Vector4.Lerp(col, MsrImGuiStyle.TextPrimary, 0.75f)), shown);
            if (noteW > 0f)
                dl.AddText(new Vector2(tx + ImGui.CalcTextSize(shown).x + MsrImGuiStyle.Space2, ty), U32(MsrImGuiStyle.TextMuted), note);

            ImGui.PushID(id);
            ImGui.Dummy(new Vector2(tx - p.x + areaW, h));
            textHovered = ImGui.IsItemHovered();
            if (textHovered && !ReferenceEquals(shown, text))
                MsrImGuiWidgets.SetHoverHint(text, MsrHintTone.Info, null);

            bool clicked = false;
            if (hasBtn)
            {
                ImGui.SetCursorScreenPos(new Vector2(p.x + w - btnW - 3f, p.y + 3f));
                clicked = MsrImGuiWidgets.Button(actionLabel, MsrImGuiStyle.ToneDark);
            }
            ImGui.PopID();
            ImGui.SetCursorScreenPos(p);
            ImGui.Dummy(new Vector2(w, h));
            return clicked;
        }

        // =====================================================================
        // EMPTY STATE: what goes here, and how to get some
        // =====================================================================

        /// <summary>
        /// Quiet placeholder for an empty list or panel: title, one-line explanation, optional action.
        /// Outline only, so nothing competes with real content. Returns true when the action is clicked.
        /// </summary>
        public static bool EmptyState(string title, string body, string actionLabel = null, MsrTone actionTone = MsrTone.Info)
        {
            float w = ImGui.GetContentRegionAvail().x;
            Vector2 p = ImGui.GetCursorScreenPos();
            float blockW = Mathf.Min(w - MsrImGuiStyle.Space4 * 2f, 640f);
            float bx = p.x + Mathf.Floor((w - blockW) * 0.5f);
            float y = p.y + MsrImGuiStyle.Space4;

            if (!string.IsNullOrEmpty(title))
            {
                float tw = ImGui.CalcTextSize(title).x;
                ImGui.SetCursorScreenPos(new Vector2(p.x + Mathf.Max(MsrImGuiStyle.Space3, Mathf.Floor((w - tw) * 0.5f)), y));
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, MsrImGuiWidgets.TruncateToWidth(title, w - MsrImGuiStyle.Space4));
                y = ImGui.GetItemRectMax().y + MsrImGuiStyle.Space1;
            }

            if (!string.IsNullOrEmpty(body))
            {
                float bw = ImGui.CalcTextSize(body).x;
                if (bw <= blockW)
                {
                    ImGui.SetCursorScreenPos(new Vector2(p.x + Mathf.Floor((w - bw) * 0.5f), y));
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, body);
                }
                else
                {
                    ImGui.SetCursorScreenPos(new Vector2(bx, y));
                    ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + blockW);
                    ImGui.PushStyleColor(ImGuiCol.Text, MsrImGuiStyle.TextMuted);
                    ImGui.TextUnformatted(body);
                    ImGui.PopStyleColor();
                    ImGui.PopTextWrapPos();
                }
                y = ImGui.GetItemRectMax().y;
            }

            bool clicked = false;
            if (!string.IsNullOrEmpty(actionLabel))
            {
                y += MsrImGuiStyle.Space2;
                float btnW = MsrImGuiWidgets.MeasureButtonWidth(actionLabel);
                ImGui.SetCursorScreenPos(new Vector2(p.x + Mathf.Floor((w - btnW) * 0.5f), y));
                clicked = MsrImGuiWidgets.Button(actionLabel, MsrImGuiStyle.ToneButton(actionTone));
                y = ImGui.GetItemRectMax().y;
            }

            float h = Mathf.Ceil(y + MsrImGuiStyle.Space4 - p.y);
            ImGui.GetWindowDrawList().AddRect(p, p + new Vector2(w, h), U32(MsrImGuiStyle.BorderSubtle), MsrImGuiStyle.RadiusLg, 1f);
            ImGui.SetCursorScreenPos(p);
            ImGui.Dummy(new Vector2(w, h));
            return clicked;
        }
    }
}
