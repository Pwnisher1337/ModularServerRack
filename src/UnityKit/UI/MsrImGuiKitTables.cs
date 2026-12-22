using ImGuiNET;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Declarative column spec for <see cref="MsrKit.BeginDataTable"/>. Keep as a static array or stack-allocated
    /// scratch array so per-frame table rendering allocates zero garbage.
    /// </summary>
    internal readonly struct MsrTableColumn
    {
        public readonly string Header;
        public readonly bool IsStretch;
        public readonly float WidthOrWeight;
        public readonly ImGuiTableColumnFlags ExtraFlags;

        public MsrTableColumn(string header, bool isStretch, float widthOrWeight, ImGuiTableColumnFlags extraFlags = ImGuiTableColumnFlags.None)
        {
            Header = header ?? string.Empty;
            IsStretch = isStretch;
            WidthOrWeight = widthOrWeight;
            ExtraFlags = extraFlags;
        }

        public static MsrTableColumn Fixed(string header, float width, ImGuiTableColumnFlags extraFlags = ImGuiTableColumnFlags.None)
            => new MsrTableColumn(header, isStretch: false, widthOrWeight: width, extraFlags: extraFlags);

        public static MsrTableColumn Stretch(string header, float weight = 1f, ImGuiTableColumnFlags extraFlags = ImGuiTableColumnFlags.None)
            => new MsrTableColumn(header, isStretch: true, widthOrWeight: weight, extraFlags: extraFlags);

        public static MsrTableColumn Status(float width = 0f, string header = "Status")
            => new MsrTableColumn(header, isStretch: false, widthOrWeight: width > 0f ? width : MsrKit.MeasureCellStatus("THROTTLE") + 16f);

        public static MsrTableColumn Actions(float width, string header = "##act")
            => new MsrTableColumn(header, isStretch: false, widthOrWeight: width, extraFlags: ImGuiTableColumnFlags.NoSort);
    }

    /// <summary>
    /// Table Component &amp; cell primitives (Phases 3–4). The aim is one quiet grid where only exceptions stand out:
    /// <list type="bullet">
    /// <item>declarative setup via <see cref="BeginDataTable"/> / <see cref="DataRow(int, bool, float)"/> / <see cref="EndDataTable"/>;</item>
    /// <item>no vertical grid lines, muted headers (<see cref="DataTableFlags"/>, <see cref="TableHeaders"/>);</item>
    /// <item>typed auto-aligned cells (<see cref="CellText"/>, <see cref="CellRight"/>, <see cref="CellStatusCol(string, Vector4, string)"/>, <see cref="CellMeterCol"/>, <see cref="CellLinkCol"/>, <see cref="CellActions(string, in MsrAction, in MsrAction, int, bool, string, string)"/>);</item>
    /// <item>row actions as ghost buttons with smart overflow (<see cref="RowAction"/>, <see cref="RowActions(string, in MsrAction, in MsrAction, int, bool, string, string)"/>).</item>
    /// </list>
    /// </summary>
    internal static partial class MsrKit
    {
        private static readonly bool[] _tableAlignStack = new bool[8];
        private static int _tableDepth;

        private static bool CurrentTableAlignsToFrame =>
            _tableDepth > 0 && _tableDepth <= _tableAlignStack.Length && _tableAlignStack[_tableDepth - 1];

        /// <summary>Zebra rows, horizontal row lines only, outer frame, stretch columns.</summary>
        public const ImGuiTableFlags DataTableFlags =
            ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.BordersOuter |
            ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.PadOuterX;

        /// <summary>Minimum row height for one line of cells (text, tags, cell meters).</summary>
        public static float DataRowHeight => Mathf.Ceil(LineH + 12f);

        /// <summary>
        /// Opens a styled Data Table, configures all columns, freezes the header when scrollable, and draws
        /// muted headers. Pair with <see cref="EndDataTable"/> only when this returns <c>true</c>.
        /// Set <paramref name="alignToFrame"/> to <c>true</c> if rows also contain frame-height controls (combos/inputs).
        /// </summary>
        public static bool BeginDataTable(
            string id,
            MsrTableColumn[] columns,
            int columnCount = -1,
            float maxHeight = 0f,
            bool freezeHeader = true,
            bool alignToFrame = false,
            ImGuiTableFlags extraFlags = ImGuiTableFlags.None)
        {
            if (columns == null) return false;
            int n = columnCount >= 0 && columnCount < columns.Length ? columnCount : columns.Length;
            if (n <= 0) return false;

            ImGuiTableFlags flags = DataTableFlags | extraFlags;
            if (maxHeight > 0f) flags |= ImGuiTableFlags.ScrollY;

            bool opened = maxHeight > 0f
                ? ImGui.BeginTable(id, n, flags, new Vector2(0f, maxHeight))
                : ImGui.BeginTable(id, n, flags);
            if (!opened) return false;

            if (_tableDepth < _tableAlignStack.Length)
                _tableAlignStack[_tableDepth] = alignToFrame;
            _tableDepth++;

            if (freezeHeader && (flags & ImGuiTableFlags.ScrollY) != 0)
                ImGui.TableSetupScrollFreeze(0, 1);

            for (int i = 0; i < n; i++)
            {
                ref readonly MsrTableColumn c = ref columns[i];
                ImGuiTableColumnFlags cf = (c.IsStretch ? ImGuiTableColumnFlags.WidthStretch : ImGuiTableColumnFlags.WidthFixed) | c.ExtraFlags;
                ImGui.TableSetupColumn(c.Header, cf, c.WidthOrWeight);
            }

            TableHeaders();
            return true;
        }

        public static void EndDataTable()
        {
            if (_tableDepth > 0) _tableDepth--;
            ImGui.EndTable();
        }

        public static void DataRow(int rowId, bool selected = false, float minHeight = 0f)
        {
            ImGui.PushID(rowId);
            ImGui.TableNextRow(ImGuiTableRowFlags.None, minHeight > 0f ? minHeight : DataRowHeight);
            if (selected) HighlightRow();
        }

        public static void DataRow(string rowId, bool selected = false, float minHeight = 0f)
        {
            ImGui.PushID(rowId ?? string.Empty);
            ImGui.TableNextRow(ImGuiTableRowFlags.None, minHeight > 0f ? minHeight : DataRowHeight);
            if (selected) HighlightRow();
        }

        public static void EndDataRow()
        {
            ImGui.PopID();
        }

        /// <summary>Quiet empty placeholder matching the Table Component when a list has 0 rows.</summary>
        public static bool DataTableEmpty(string title, string body, string actionLabel = null, MsrTone actionTone = MsrTone.Info)
        {
            return EmptyState(title, body, actionLabel, actionTone);
        }

        // =====================================================================
        // TYPED COLUMN-ADVANCING TABLE CELLS (use inside DataRow .. EndDataRow)
        // =====================================================================

        public static void CellText(string text, Vector4? color = null, string hint = null, string hintTag = null)
        {
            ImGui.TableNextColumn();
            if (CurrentTableAlignsToFrame) CellAlignText();
            string raw = text ?? string.Empty;
            string shown = MsrImGuiWidgets.TruncateToWidth(raw, Mathf.Max(20f, ImGui.GetContentRegionAvail().x));
            MsrImGuiWidgets.TextColored(color ?? MsrImGuiStyle.TextPrimary, shown);
            if (ImGui.IsItemHovered())
            {
                if (!string.IsNullOrEmpty(hint)) MsrImGuiWidgets.SetHoverHint(hint, MsrHintTone.Info, hintTag);
                else if (!ReferenceEquals(shown, raw)) MsrImGuiWidgets.SetHoverHint(raw, MsrHintTone.Info, hintTag);
            }
        }

        public static void CellMuted(string text, string hint = null, string hintTag = null)
        {
            CellText(text, MsrImGuiStyle.TextMuted, hint, hintTag);
        }

        /// <summary>Right-aligned numeric/price/count cell.</summary>
        public static void CellRight(string text, Vector4? color = null, string hint = null, string hintTag = null)
        {
            ImGui.TableNextColumn();
            if (CurrentTableAlignsToFrame) CellAlignText();
            string raw = text ?? string.Empty;
            float avail = ImGui.GetContentRegionAvail().x;
            float tw = ImGui.CalcTextSize(raw).x;
            if (tw < avail)
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + avail - tw);
            string shown = tw > avail ? MsrImGuiWidgets.TruncateToWidth(raw, Mathf.Max(20f, avail)) : raw;
            MsrImGuiWidgets.TextColored(color ?? MsrImGuiStyle.TextPrimary, shown);
            if (ImGui.IsItemHovered())
            {
                if (!string.IsNullOrEmpty(hint)) MsrImGuiWidgets.SetHoverHint(hint, MsrHintTone.Metric, hintTag);
                else if (!ReferenceEquals(shown, raw)) MsrImGuiWidgets.SetHoverHint(raw, MsrHintTone.Metric, hintTag);
            }
        }

        public static void CellStatusCol(string text, Vector4 color, string hint = null)
        {
            ImGui.TableNextColumn();
            if (CurrentTableAlignsToFrame) CellAlignToFrame();
            CellStatus(text, color, hint);
        }

        public static void CellStatusCol(string text, MsrTone tone, string hint = null)
        {
            CellStatusCol(text, MsrImGuiStyle.ToneColor(tone), hint);
        }

        public static bool CellTagCol(string text, Vector4 textColor, string hint = null, bool clickable = false)
        {
            ImGui.TableNextColumn();
            if (CurrentTableAlignsToFrame) CellAlignToFrame(PillHeight);
            return Tag(text, textColor, hint, clickable);
        }

        public static bool CellLinkCol(string text, Vector4 color, string hint = null, string hintTag = null)
        {
            ImGui.TableNextColumn();
            if (CurrentTableAlignsToFrame) CellAlignText();
            return LinkText(text, color, 0f, hint, hintTag);
        }

        public static void CellMeterCol(float fraction, string text, MsrTone tone, string hint = null)
        {
            ImGui.TableNextColumn();
            if (CurrentTableAlignsToFrame) CellAlignToFrame(CellMeterHeight);
            CellMeter(fraction, text, tone, hint);
        }

        public static bool CellSingleAction(
            string id,
            string label,
            MsrTone tone = MsrTone.Info,
            bool disabled = false,
            bool active = false,
            string hint = null,
            string hintTag = null)
        {
            ImGui.TableNextColumn();
            if (CurrentTableAlignsToFrame) CellAlignToFrame(PillHeight);
            bool clicked = RowAction(id, label, tone, disabled, active);
            if (!string.IsNullOrEmpty(hint) && ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint(hint, MsrHintTone.Info, hintTag);
            return clicked;
        }

        public static int CellActions(
            string popupId,
            in MsrAction a0,
            in MsrAction a1,
            int maxInline = 99,
            bool foldToMenu = false,
            string overflowLabel = "...",
            string overflowHint = null)
        {
            ImGui.TableNextColumn();
            if (CurrentTableAlignsToFrame) CellAlignToFrame(PillHeight);
            return RowActions(popupId, a0, a1, maxInline, foldToMenu, overflowLabel, overflowHint);
        }

        public static int CellActions(
            string popupId,
            in MsrAction a0,
            in MsrAction a1,
            in MsrAction a2,
            int maxInline = 99,
            bool foldToMenu = false,
            string overflowLabel = "...",
            string overflowHint = null)
        {
            ImGui.TableNextColumn();
            if (CurrentTableAlignsToFrame) CellAlignToFrame(PillHeight);
            return RowActions(popupId, a0, a1, a2, maxInline, foldToMenu, overflowLabel, overflowHint);
        }

        public static int CellActions(
            string popupId,
            in MsrAction a0,
            in MsrAction a1,
            in MsrAction a2,
            in MsrAction a3,
            int maxInline = 99,
            bool foldToMenu = false,
            string overflowLabel = "...",
            string overflowHint = null)
        {
            ImGui.TableNextColumn();
            if (CurrentTableAlignsToFrame) CellAlignToFrame(PillHeight);
            return RowActions(popupId, a0, a1, a2, a3, maxInline, foldToMenu, overflowLabel, overflowHint);
        }

        /// <summary>Header row in muted text, so column titles stop competing with the data.</summary>
        public static void TableHeaders()
        {
            ImGui.PushStyleColor(ImGuiCol.Text, MsrImGuiStyle.TextMuted);
            ImGui.TableHeadersRow();
            ImGui.PopStyleColor();
        }

        /// <summary>Marks the current row as selected (steel-blue row background).</summary>
        public static void HighlightRow()
        {
            ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg1, U32(MsrImGuiStyle.CardSelectedBg));
        }

        /// <summary>
        /// In rows that also hold frame-height widgets (combos, inputs): call before plain text. Uses ImGui's own
        /// text baseline, which a table also applies to text cells after a frame widget, so both cases line up.
        /// </summary>
        public static void CellAlignText()
        {
            ImGui.AlignTextToFramePadding();
        }

        /// <summary>
        /// In rows that also hold frame-height widgets: call before a custom-drawn item (status, meter, tag, row
        /// action) of <paramref name="itemHeight"/> so it sits on the same centre line. 0 = one text line.
        /// </summary>
        public static void CellAlignToFrame(float itemHeight = 0f)
        {
            float h = itemHeight > 0f ? itemHeight : LineH;
            float off = Mathf.Floor((MsrImGuiWidgets.FrameHeight - h) * 0.5f);
            if (off > 0f) ImGui.SetCursorPosY(ImGui.GetCursorPosY() + off);
        }

        // =====================================================================
        // STATUS CELL
        // =====================================================================
        private const float CellDotR = 3.5f;
        private const float CellDotSlot = 13f;

        public static float MeasureCellStatus(string text)
        {
            return Mathf.Ceil(CellDotSlot + ImGui.CalcTextSize(text ?? string.Empty).x);
        }

        /// <summary>
        /// Dot + state word. When the colour is the normal Ok green the word is grey, so a column of RUNNING / ONLINE
        /// reads as calm and the odd DEGRADED or OFFLINE row is what the eye finds.
        /// </summary>
        public static void CellStatus(string text, Vector4 color, string hint = null)
        {
            if (text == null) text = string.Empty;
            Vector2 p = ImGui.GetCursorScreenPos();
            float lh = LineH;
            bool normal = color == MsrImGuiStyle.StatusOk;
            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            dl.AddCircleFilled(new Vector2(p.x + CellDotR + 1f, p.y + lh * 0.5f), CellDotR, U32(color), 10);
            dl.AddText(new Vector2(p.x + CellDotSlot, p.y),
                U32(normal ? MsrImGuiStyle.TextSecondary : Vector4.Lerp(color, MsrImGuiStyle.TextPrimary, 0.20f)), text);
            ImGui.Dummy(new Vector2(MeasureCellStatus(text), lh));
            if (hint != null && ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint(hint, MsrHintTone.Info, text);
        }

        public static void CellStatus(string text, MsrTone tone, string hint = null)
        {
            CellStatus(text, MsrImGuiStyle.ToneColor(tone), hint);
        }

        /// <summary>
        /// Status as a dot only (narrow tables: put it in front of the name instead of a Status column).
        /// The state word goes to the hint bar on hover. Follow with <c>ImGui.SameLine(0, 0)</c>.
        /// </summary>
        public static void CellStatusDot(string text, Vector4 color)
        {
            Vector2 p = ImGui.GetCursorScreenPos();
            float lh = LineH;
            ImGui.GetWindowDrawList().AddCircleFilled(new Vector2(p.x + CellDotR + 1f, p.y + lh * 0.5f), CellDotR, U32(color), 10);
            ImGui.Dummy(new Vector2(CellDotSlot, lh));
            if (!string.IsNullOrEmpty(text) && ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint(text, MsrHintTone.Info, "STATUS");
        }

        // =====================================================================
        // METER CELL
        // =====================================================================
        private const float CellTrackH = 3f;

        /// <summary>Height of a <see cref="CellMeter"/> (text line + gap + hairline bar).</summary>
        public static float CellMeterHeight => Mathf.Ceil(LineH + 2f + CellTrackH);

        /// <summary>
        /// Value text with a hairline bar underneath, filling the cell width. Replaces bars with text printed on
        /// top, which got cut to "20.6 GHz / 96...." in narrow columns. Full text goes to the hint bar when cut.
        /// </summary>
        public static void CellMeter(float fraction, string text, MsrTone tone, string hint = null)
        {
            if (text == null) text = string.Empty;
            float w = Mathf.Max(24f, ImGui.GetContentRegionAvail().x);
            Vector2 p = ImGui.GetCursorScreenPos();
            float lh = LineH;
            ImDrawListPtr dl = ImGui.GetWindowDrawList();

            string shown = MsrImGuiWidgets.TruncateToWidth(text, w);
            dl.AddText(p, U32(MsrImGuiStyle.TextPrimary), shown);
            DrawTrack(dl, new Vector2(p.x, p.y + lh + 2f), w, CellTrackH, fraction, MsrImGuiStyle.ToneColor(tone));
            ImGui.Dummy(new Vector2(w, CellMeterHeight));

            if (ImGui.IsItemHovered())
            {
                if (hint != null) MsrImGuiWidgets.SetHoverHint(hint, MsrHintTone.Metric, null);
                else if (!ReferenceEquals(shown, text)) MsrImGuiWidgets.SetHoverHint(text, MsrHintTone.Metric, null);
            }
        }

        // =====================================================================
        // LINK TEXT
        // =====================================================================

        /// <summary>
        /// Clickable text (host, cluster, contract). Plain colour at rest, underline on hover; returns true on
        /// left-click. Truncates to <paramref name="maxWidth"/> (0 = rest of the cell) and puts the full text in the
        /// hint bar when cut, unless <paramref name="hint"/> is given.
        /// </summary>
        public static bool LinkText(string text, Vector4 color, float maxWidth = 0f, string hint = null, string hintTag = null)
        {
            if (string.IsNullOrEmpty(text)) return false;
            float budget = maxWidth > 0f ? maxWidth : Mathf.Max(24f, ImGui.GetContentRegionAvail().x);
            string shown = MsrImGuiWidgets.TruncateToWidth(text, budget);
            MsrImGuiWidgets.TextColored(color, shown);
            if (!ImGui.IsItemHovered()) return false;

            Vector2 min = ImGui.GetItemRectMin();
            Vector2 max = ImGui.GetItemRectMax();
            ImGui.GetWindowDrawList().AddLine(new Vector2(min.x, max.y), new Vector2(max.x, max.y), MsrImGuiStyle.WithAlpha(color, 0.85f), 1f);
            if (hint != null) MsrImGuiWidgets.SetHoverHint(hint, MsrHintTone.Info, hintTag);
            else if (!ReferenceEquals(shown, text)) MsrImGuiWidgets.SetHoverHint(text, MsrHintTone.Info, hintTag);
            return ImGui.IsItemClicked(ImGuiMouseButton.Left);
        }

        // =====================================================================
        // ROW ACTION
        // =====================================================================
        public static float MeasureRowAction(string label)
        {
            return Mathf.Ceil(ImGui.CalcTextSize(label ?? string.Empty).x + TagPadX * 2f);
        }

        /// <summary>
        /// Ghost button for per-row actions (Move, Drain, Locate, Edit...). Grey text with no box at rest, tinted
        /// with <paramref name="tone"/> on hover; <paramref name="active"/> keeps the tint (e.g. locating).
        /// Disabled actions stay visible but dim, and still report hover so the caller can explain why.
        /// </summary>
        public static bool RowAction(string id, string label, MsrTone tone = MsrTone.Info, bool disabled = false, bool active = false)
        {
            if (label == null) label = string.Empty;
            float w = MeasureRowAction(label);
            float h = PillHeight;
            Vector2 p = ImGui.GetCursorScreenPos();

            bool clicked = ImGui.InvisibleButton(id, new Vector2(w, h)) && !disabled;
            bool hovered = !disabled && ImGui.IsItemHovered();
            bool held = hovered && ImGui.IsItemActive();

            Vector4 toneCol = MsrImGuiStyle.ToneColor(tone);
            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            if (hovered || active)
            {
                float a = held ? 0.32f : hovered ? 0.18f : 0.12f;
                dl.AddRectFilled(p, p + new Vector2(w, h), MsrImGuiStyle.WithAlpha(toneCol, a), MsrImGuiStyle.RadiusSm);
            }
            if (hovered)
                dl.AddRect(p, p + new Vector2(w, h), MsrImGuiStyle.WithAlpha(toneCol, 0.55f), MsrImGuiStyle.RadiusSm, 1f);

            Vector4 tc = disabled ? new Vector4(MsrImGuiStyle.TextMuted.x, MsrImGuiStyle.TextMuted.y, MsrImGuiStyle.TextMuted.z, 0.45f)
                       : hovered ? Vector4.Lerp(toneCol, MsrImGuiStyle.TextPrimary, 0.35f)
                       : active ? toneCol
                       : MsrImGuiStyle.TextSecondary;
            dl.AddText(new Vector2(p.x + TagPadX, p.y + TagPadY), U32(tc), label);
            return clicked;
        }
    }
}
