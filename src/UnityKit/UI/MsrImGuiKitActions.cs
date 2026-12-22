using ImGuiNET;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Declarative descriptor for one command inside <see cref="MsrKit.RowActions"/> or
    /// <see cref="MsrKit.ActionBar"/>. Value type (zero heap allocations per frame).
    /// </summary>
    internal readonly struct MsrAction
    {
        public readonly string Id;
        public readonly string Label;
        public readonly MsrTone Tone;
        public readonly string Hint;
        public readonly string HintTag;
        public readonly MsrHintTone HintTone;
        public readonly bool Disabled;
        public readonly bool Active;
        public readonly bool Primary;
        public readonly bool SeparatorBefore;
        public readonly bool Hidden;

        public MsrAction(
            string id,
            string label,
            MsrTone tone = MsrTone.Info,
            string hint = null,
            string hintTag = null,
            MsrHintTone hintTone = MsrHintTone.Info,
            bool disabled = false,
            bool active = false,
            bool primary = false,
            bool separatorBefore = false,
            bool hidden = false)
        {
            Id = id;
            Label = label;
            Tone = tone;
            Hint = hint;
            HintTag = hintTag;
            HintTone = hintTone;
            Disabled = disabled;
            Active = active;
            Primary = primary;
            SeparatorBefore = separatorBefore;
            Hidden = hidden;
        }

        public static MsrAction Ghost(
            string id,
            string label,
            MsrTone tone = MsrTone.Info,
            string hint = null,
            string hintTag = null,
            bool disabled = false,
            bool active = false,
            bool separatorBefore = false,
            bool hidden = false,
            MsrHintTone hintTone = MsrHintTone.Info)
        {
            return new MsrAction(id, label, tone, hint, hintTag, hintTone, disabled, active,
                primary: false, separatorBefore: separatorBefore, hidden: hidden);
        }

        public static MsrAction PrimaryBtn(
            string id,
            string label,
            MsrTone tone = MsrTone.Brand,
            string hint = null,
            string hintTag = null,
            bool disabled = false,
            bool active = false,
            bool hidden = false,
            MsrHintTone hintTone = MsrHintTone.Info)
        {
            return new MsrAction(id, label, tone, hint, hintTag, hintTone, disabled, active,
                primary: true, separatorBefore: false, hidden: hidden);
        }

        public static MsrAction Danger(
            string id,
            string label,
            string hint = null,
            string hintTag = null,
            bool disabled = false,
            bool primary = false,
            bool separatorBefore = true,
            bool hidden = false,
            MsrHintTone hintTone = MsrHintTone.Warn)
        {
            return new MsrAction(id, label, MsrTone.Danger, hint, hintTag, hintTone, disabled, active: false,
                primary: primary, separatorBefore: separatorBefore, hidden: hidden);
        }
    }

    /// <summary>
    /// Action Component (Phase 4): consolidates scattered row buttons and header button clusters into two
    /// consistent, zero-allocation primitives:
    /// <list type="bullet">
    /// <item><b><see cref="RowActions(string, in MsrAction, in MsrAction, int, bool, string, string)"/></b>:
    /// calm hover-tinted ghost actions for table/list rows, with automatic overflow into a clean
    /// <c>...</c> / <c>Actions</c> popup menu when narrow or when <c>maxInline</c> is exceeded.</item>
    /// <item><b><see cref="ActionBar(string, in MsrAction, in MsrAction, bool, bool, string)"/></b>:
    /// panel/card header bar enforcing at most one filled primary CTA alongside quiet ghost secondary actions,
    /// with optional right-alignment and automatic overflow on narrow viewports.</item>
    /// </list>
    /// Returns the clicked action index (<c>0..N-1</c>) or <c>-1</c> when none was clicked (zero closures / zero GC).
    /// </summary>
    internal static partial class MsrKit
    {
        private const float RowActionGap = 2f;
        private const float ActionBarGap = 4f;
        private const string DefaultOverflowLabel = "...";

        // Reusable scratch buffer & pre-cached fallback IDs (zero heap allocations per frame).
        private static readonly MsrAction[] _actBuf = new MsrAction[8];
        private static readonly string[] _rowFallbackIds = { "##ra_0", "##ra_1", "##ra_2", "##ra_3", "##ra_4", "##ra_5", "##ra_6", "##ra_7" };
        private static readonly string[] _barFallbackIds = { "##ab_0", "##ab_1", "##ab_2", "##ab_3", "##ab_4", "##ab_5", "##ab_6", "##ab_7" };

        // =====================================================================
        // ROW ACTIONS (table cells & list rows — inline + smart overflow menu)
        // =====================================================================

        public static float MeasureRowActionsWidth(string label0, string label1 = null, string label2 = null, string label3 = null)
        {
            float w = 0f;
            int n = 0;
            if (!string.IsNullOrEmpty(label0)) { w += MeasureRowAction(label0); n++; }
            if (!string.IsNullOrEmpty(label1)) { if (n > 0) w += RowActionGap; w += MeasureRowAction(label1); n++; }
            if (!string.IsNullOrEmpty(label2)) { if (n > 0) w += RowActionGap; w += MeasureRowAction(label2); n++; }
            if (!string.IsNullOrEmpty(label3)) { if (n > 0) w += RowActionGap; w += MeasureRowAction(label3); n++; }
            return w;
        }

        public static float MeasureRowActionsMenuWidth(string overflowLabel = DefaultOverflowLabel)
        {
            return MeasureRowAction(string.IsNullOrEmpty(overflowLabel) ? DefaultOverflowLabel : overflowLabel);
        }

        public static int RowActions(
            string popupId,
            in MsrAction a0,
            in MsrAction a1,
            int maxInline = 99,
            bool foldToMenu = false,
            string overflowLabel = DefaultOverflowLabel,
            string overflowHint = null)
        {
            _actBuf[0] = a0;
            _actBuf[1] = a1;
            return DrawRowActionsCore(popupId, _actBuf, 2, maxInline, foldToMenu, overflowLabel, overflowHint);
        }

        public static int RowActions(
            string popupId,
            in MsrAction a0,
            in MsrAction a1,
            in MsrAction a2,
            int maxInline = 99,
            bool foldToMenu = false,
            string overflowLabel = DefaultOverflowLabel,
            string overflowHint = null)
        {
            _actBuf[0] = a0;
            _actBuf[1] = a1;
            _actBuf[2] = a2;
            return DrawRowActionsCore(popupId, _actBuf, 3, maxInline, foldToMenu, overflowLabel, overflowHint);
        }

        public static int RowActions(
            string popupId,
            in MsrAction a0,
            in MsrAction a1,
            in MsrAction a2,
            in MsrAction a3,
            int maxInline = 99,
            bool foldToMenu = false,
            string overflowLabel = DefaultOverflowLabel,
            string overflowHint = null)
        {
            _actBuf[0] = a0;
            _actBuf[1] = a1;
            _actBuf[2] = a2;
            _actBuf[3] = a3;
            return DrawRowActionsCore(popupId, _actBuf, 4, maxInline, foldToMenu, overflowLabel, overflowHint);
        }

        public static int RowActions(
            string popupId,
            MsrAction[] actions,
            int count = -1,
            int maxInline = 99,
            bool foldToMenu = false,
            string overflowLabel = DefaultOverflowLabel,
            string overflowHint = null)
        {
            if (actions == null) return -1;
            int n = count >= 0 && count < actions.Length ? count : actions.Length;
            return DrawRowActionsCore(popupId, actions, n, maxInline, foldToMenu, overflowLabel, overflowHint);
        }

        /// <summary>
        /// Index of the action under the mouse in the last <c>RowActions</c> call (inline or in its open menu), else -1.
        /// Lets a table leave <see cref="MsrAction.Hint"/> empty and build the text for that one action only.
        /// </summary>
        public static int HoveredRowAction { get; private set; } = -1;

        private static int DrawRowActionsCore(
            string popupId,
            MsrAction[] actions,
            int count,
            int maxInline,
            bool foldToMenu,
            string overflowLabel,
            string overflowHint)
        {
            HoveredRowAction = -1;
            int visibleCount = 0;
            for (int i = 0; i < count; i++)
            {
                if (!actions[i].Hidden && !string.IsNullOrEmpty(actions[i].Label))
                    visibleCount++;
            }
            if (visibleCount == 0) return -1;

            string ovLabel = string.IsNullOrEmpty(overflowLabel) ? DefaultOverflowLabel : overflowLabel;
            float ovW = MeasureRowAction(ovLabel);
            float avail = ImGui.GetContentRegionAvail().x;

            // Decide how many visible items fit inline before spilling into the overflow menu.
            int inlineCap = foldToMenu ? 0 : Mathf.Max(0, maxInline);
            int inlineVisible = 0;

            if (inlineCap > 0)
            {
                // First check if ALL visible actions fit cleanly inline with no menu needed.
                if (visibleCount <= inlineCap)
                {
                    float totalW = 0f;
                    int seen = 0;
                    for (int i = 0; i < count; i++)
                    {
                        if (actions[i].Hidden || string.IsNullOrEmpty(actions[i].Label)) continue;
                        if (seen > 0) totalW += RowActionGap;
                        totalW += MeasureRowAction(actions[i].Label);
                        seen++;
                    }
                    if (totalW <= avail + 2f)
                    {
                        inlineVisible = visibleCount;
                    }
                }

                // Otherwise pack as many inline items as fit while reserving room for the overflow trigger.
                if (inlineVisible == 0 && visibleCount > 1)
                {
                    float used = 0f;
                    int fit = 0;
                    int limit = Mathf.Min(inlineCap, visibleCount - 1);
                    for (int i = 0; i < count && fit < limit; i++)
                    {
                        if (actions[i].Hidden || string.IsNullOrEmpty(actions[i].Label)) continue;
                        float nextW = MeasureRowAction(actions[i].Label);
                        float needed = (fit > 0 ? RowActionGap : 0f) + nextW + RowActionGap + ovW;
                        if (used + needed <= avail + 2f)
                        {
                            used += (fit > 0 ? RowActionGap : 0f) + nextW;
                            fit++;
                        }
                        else
                        {
                            break;
                        }
                    }
                    inlineVisible = fit;
                }
                else if (inlineVisible == 0 && visibleCount == 1)
                {
                    // Single visible action always renders inline rather than inside a 1-item menu.
                    inlineVisible = 1;
                }
            }

            int clicked = -1;
            int drawnInline = 0;
            bool hasOverflow = visibleCount > inlineVisible;
            bool overflowHasActive = false;

            for (int i = 0; i < count; i++)
            {
                ref readonly MsrAction a = ref actions[i];
                if (a.Hidden || string.IsNullOrEmpty(a.Label)) continue;

                if (drawnInline < inlineVisible)
                {
                    if (drawnInline > 0) ImGui.SameLine(0f, RowActionGap);
                    string id = !string.IsNullOrEmpty(a.Id) ? a.Id : _rowFallbackIds[i & 7];
                    if (RowAction(id, a.Label, a.Tone, a.Disabled, a.Active))
                        clicked = i;
                    if (ImGui.IsItemHovered())
                    {
                        HoveredRowAction = i;
                        if (!string.IsNullOrEmpty(a.Hint)) MsrImGuiWidgets.SetHoverHint(a.Hint, a.HintTone, a.HintTag);
                    }
                    drawnInline++;
                }
                else if (a.Active)
                {
                    overflowHasActive = true;
                }
            }

            if (hasOverflow)
            {
                if (drawnInline > 0) ImGui.SameLine(0f, RowActionGap);
                ImGui.PushID(string.IsNullOrEmpty(popupId) ? "##actPop" : popupId);
                if (RowAction("##ovBtn", ovLabel, overflowHasActive ? MsrTone.Brand : MsrTone.Info, disabled: false, active: overflowHasActive))
                    ImGui.OpenPopup("##ovMenu");
                if (ImGui.IsItemHovered())
                    MsrImGuiWidgets.SetHoverHint(
                        string.IsNullOrEmpty(overflowHint) ? "More row actions..." : overflowHint,
                        MsrHintTone.Info,
                        "ACTIONS");

                int menuClicked = DrawActionOverflowPopup("##ovMenu", actions, count, skipFirstVisible: inlineVisible);
                if (menuClicked >= 0) clicked = menuClicked;
                ImGui.PopID();
            }

            return clicked;
        }

        // =====================================================================
        // ACTION BAR (panel & card headers — 1 primary CTA + quiet ghost actions)
        // =====================================================================

        public static float MeasureActionBar(in MsrAction a0, in MsrAction a1)
        {
            _actBuf[0] = a0;
            _actBuf[1] = a1;
            return MeasureActionBarCore(_actBuf, 2);
        }

        public static float MeasureActionBar(in MsrAction a0, in MsrAction a1, in MsrAction a2)
        {
            _actBuf[0] = a0;
            _actBuf[1] = a1;
            _actBuf[2] = a2;
            return MeasureActionBarCore(_actBuf, 3);
        }

        public static float MeasureActionBar(in MsrAction a0, in MsrAction a1, in MsrAction a2, in MsrAction a3)
        {
            _actBuf[0] = a0;
            _actBuf[1] = a1;
            _actBuf[2] = a2;
            _actBuf[3] = a3;
            return MeasureActionBarCore(_actBuf, 4);
        }

        public static float MeasureActionBar(MsrAction[] actions, int count = -1)
        {
            if (actions == null) return 0f;
            int n = count >= 0 && count < actions.Length ? count : actions.Length;
            return MeasureActionBarCore(actions, n);
        }

        private static float MeasureActionBarItem(in MsrAction a)
        {
            return a.Primary
                ? MsrImGuiWidgets.MeasureButtonWidth(a.Label)
                : MsrNav.MeasureGhostButton(a.Label);
        }

        private static float MeasureActionBarCore(MsrAction[] actions, int count)
        {
            float w = 0f;
            int seen = 0;
            for (int i = 0; i < count; i++)
            {
                if (actions[i].Hidden || string.IsNullOrEmpty(actions[i].Label)) continue;
                if (seen > 0) w += ActionBarGap;
                w += MeasureActionBarItem(actions[i]);
                seen++;
            }
            return w;
        }

        public static int ActionBar(
            string popupId,
            in MsrAction a0,
            in MsrAction a1,
            bool rightAlign = false,
            bool allowOverflow = true,
            string overflowHint = null)
        {
            _actBuf[0] = a0;
            _actBuf[1] = a1;
            return DrawActionBarCore(popupId, _actBuf, 2, rightAlign, allowOverflow, overflowHint);
        }

        public static int ActionBar(
            string popupId,
            in MsrAction a0,
            in MsrAction a1,
            in MsrAction a2,
            bool rightAlign = false,
            bool allowOverflow = true,
            string overflowHint = null)
        {
            _actBuf[0] = a0;
            _actBuf[1] = a1;
            _actBuf[2] = a2;
            return DrawActionBarCore(popupId, _actBuf, 3, rightAlign, allowOverflow, overflowHint);
        }

        public static int ActionBar(
            string popupId,
            in MsrAction a0,
            in MsrAction a1,
            in MsrAction a2,
            in MsrAction a3,
            bool rightAlign = false,
            bool allowOverflow = true,
            string overflowHint = null)
        {
            _actBuf[0] = a0;
            _actBuf[1] = a1;
            _actBuf[2] = a2;
            _actBuf[3] = a3;
            return DrawActionBarCore(popupId, _actBuf, 4, rightAlign, allowOverflow, overflowHint);
        }

        public static int ActionBar(
            string popupId,
            MsrAction[] actions,
            int count = -1,
            bool rightAlign = false,
            bool allowOverflow = true,
            string overflowHint = null)
        {
            if (actions == null) return -1;
            int n = count >= 0 && count < actions.Length ? count : actions.Length;
            return DrawActionBarCore(popupId, actions, n, rightAlign, allowOverflow, overflowHint);
        }

        private static int DrawActionBarCore(
            string popupId,
            MsrAction[] actions,
            int count,
            bool rightAlign,
            bool allowOverflow,
            string overflowHint)
        {
            float fullW = MeasureActionBarCore(actions, count);
            if (fullW <= 0f) return -1;

            if (rightAlign)
            {
                ImGui.SameLine();
                float availAfterSameLine = ImGui.GetContentRegionAvail().x;
                if (fullW + MsrImGuiStyle.Space2 <= availAfterSameLine || !allowOverflow)
                    MsrImGuiWidgets.AlignRight(fullW, minGap: MsrImGuiStyle.Space2);
            }

            float avail = ImGui.GetContentRegionAvail().x;
            bool needOverflow = allowOverflow && fullW > avail + 2f;

            // When overflowing a header ActionBar, keep Primary buttons visible and fold secondary ghost items into '...'
            int clicked = -1;
            int drawn = 0;
            int overflowCount = 0;
            bool overflowActive = false;

            if (needOverflow)
            {
                float ovW = MsrNav.MeasureGhostButton(DefaultOverflowLabel);
                float primaryW = 0f;
                int primaryCount = 0;
                for (int i = 0; i < count; i++)
                {
                    if (actions[i].Hidden || string.IsNullOrEmpty(actions[i].Label)) continue;
                    if (actions[i].Primary)
                    {
                        if (primaryCount > 0) primaryW += ActionBarGap;
                        primaryW += MeasureActionBarItem(actions[i]);
                        primaryCount++;
                    }
                    else
                    {
                        overflowCount++;
                        if (actions[i].Active) overflowActive = true;
                    }
                }

                // If everything is Primary or nothing is secondary, render all normally
                if (overflowCount == 0)
                {
                    needOverflow = false;
                }
                else
                {
                    float barW = primaryW + (primaryCount > 0 ? ActionBarGap : 0f) + ovW;
                    if (rightAlign && barW + MsrImGuiStyle.Space2 <= avail)
                        MsrImGuiWidgets.AlignRight(barW, minGap: MsrImGuiStyle.Space2);

                    ImGui.PushID(string.IsNullOrEmpty(popupId) ? "##abPop" : popupId);
                    if (MsrNav.GhostButton(DefaultOverflowLabel, active: overflowActive))
                        ImGui.OpenPopup("##ovMenu");
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint(
                            string.IsNullOrEmpty(overflowHint) ? "More actions..." : overflowHint,
                            MsrHintTone.Info,
                            "ACTIONS");
                    drawn++;

                    int ovClicked = DrawActionOverflowPopup("##ovMenu", actions, count, skipFirstVisible: 0, onlyNonPrimary: true);
                    if (ovClicked >= 0) clicked = ovClicked;
                    ImGui.PopID();

                    for (int i = 0; i < count; i++)
                    {
                        ref readonly MsrAction a = ref actions[i];
                        if (a.Hidden || !a.Primary || string.IsNullOrEmpty(a.Label)) continue;
                        if (drawn > 0) ImGui.SameLine(0f, ActionBarGap);
                        if (DrawActionBarSingle(a, i)) clicked = i;
                        drawn++;
                    }
                    return clicked;
                }
            }

            for (int i = 0; i < count; i++)
            {
                ref readonly MsrAction a = ref actions[i];
                if (a.Hidden || string.IsNullOrEmpty(a.Label)) continue;
                if (drawn > 0) ImGui.SameLine(0f, ActionBarGap);
                if (DrawActionBarSingle(a, i)) clicked = i;
                drawn++;
            }

            return clicked;
        }

        private static bool DrawActionBarSingle(in MsrAction a, int index)
        {
            ImGui.PushID(!string.IsNullOrEmpty(a.Id) ? a.Id : _barFallbackIds[index & 7]);
            bool pressed;
            if (a.Primary)
            {
                pressed = MsrImGuiWidgets.ControlButton(a.Label, MsrImGuiStyle.ToneButton(a.Tone), disabled: a.Disabled);
            }
            else if (a.Disabled)
            {
                // Keep disabled secondary actions visible but clearly quiet & hoverable
                pressed = false;
                float w = MsrNav.MeasureGhostButton(a.Label);
                float h = MsrImGuiWidgets.FrameHeight;
                Vector2 p = ImGui.GetCursorScreenPos();
                ImGui.Dummy(new Vector2(w, h));
                Vector4 dim = new Vector4(MsrImGuiStyle.TextMuted.x, MsrImGuiStyle.TextMuted.y, MsrImGuiStyle.TextMuted.z, 0.45f);
                ImGui.GetWindowDrawList().AddText(
                    new Vector2(p.x + MsrImGuiStyle.Space3, p.y + Mathf.Floor((h - LineH) * 0.5f)),
                    U32(dim),
                    a.Label);
            }
            else
            {
                pressed = MsrNav.GhostButton(a.Label, active: a.Active, hoverTone: a.Tone);
            }

            if (!string.IsNullOrEmpty(a.Hint) && ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint(a.Hint, a.HintTone, a.HintTag);
            ImGui.PopID();
            return pressed;
        }

        // =====================================================================
        // OVERFLOW POPUP MENU (shared by RowActions & ActionBar)
        // =====================================================================

        private static int DrawActionOverflowPopup(
            string popupId,
            MsrAction[] actions,
            int count,
            int skipFirstVisible,
            bool onlyNonPrimary = false)
        {
            int clicked = -1;
            if (!ImGui.BeginPopup(popupId)) return -1;

            int visibleIdx = 0;
            int drawnInMenu = 0;
            for (int i = 0; i < count; i++)
            {
                ref readonly MsrAction a = ref actions[i];
                if (a.Hidden || string.IsNullOrEmpty(a.Label)) continue;

                if (onlyNonPrimary)
                {
                    if (a.Primary) continue;
                }
                else
                {
                    if (visibleIdx < skipFirstVisible)
                    {
                        visibleIdx++;
                        continue;
                    }
                    visibleIdx++;
                }

                if (a.SeparatorBefore && drawnInMenu > 0)
                    ImGui.Separator();

                bool tintText = !a.Disabled && (a.Tone == MsrTone.Danger || a.Active);
                if (tintText)
                    ImGui.PushStyleColor(ImGuiCol.Text, a.Tone == MsrTone.Danger ? MsrImGuiStyle.StatusErr : MsrImGuiStyle.ToneColor(a.Tone));

                bool sel = ImGui.MenuItem(a.Label, null, a.Active, !a.Disabled);

                if (tintText)
                    ImGui.PopStyleColor();

                if (sel && !a.Disabled)
                    clicked = i;

                // Also for greyed-out items: that is where the reason matters most
                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                {
                    HoveredRowAction = i;
                    if (!string.IsNullOrEmpty(a.Hint)) MsrImGuiWidgets.SetHoverHint(a.Hint, a.HintTone, a.HintTag);
                }

                drawnInMenu++;
            }

            ImGui.EndPopup();
            return clicked;
        }

        // =====================================================================
        // CONTEXTUAL [?] HANDBOOK HELP BUTTON (Jumps straight to wiki topic!)
        // =====================================================================

        /// <summary>Width of a compact square/pill <see cref="HelpButton"/> matching current frame height.</summary>
        public static float HelpButtonWidth => Mathf.Max(26f, Mathf.Ceil(MsrImGuiWidgets.FrameHeight));

        /// <summary>
        /// Draws a quiet, compact <c>[?]</c> help button that opens <see cref="MsrGuidePopup"/> straight to
        /// <paramref name="topic"/>. Designed to sit calmly beside section or modal headers with zero visual noise.
        /// </summary>
        public static bool HelpButton(
            MsrConsoleContext ctx,
            MsrGuideTopicId topic,
            string idSuffix = null,
            string customHint = null,
            float sizeOverride = 0f)
        {
            if (topic == MsrGuideTopicId.None) return false;
            float sz = sizeOverride > 0f ? sizeOverride : HelpButtonWidth;
            Vector2 pos = ImGui.GetCursorScreenPos();
            Vector2 max = pos + new Vector2(sz, sz);

            string id = string.IsNullOrEmpty(idSuffix)
                ? $"##MsrHelp_{(int)topic}"
                : $"##MsrHelp_{(int)topic}_{idSuffix}";
            bool clicked = ImGui.InvisibleButton(id, new Vector2(sz, sz));
            bool hovered = ImGui.IsItemHovered();
            bool held = ImGui.IsItemActive();

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            Vector4 bg = held ? MsrImGuiStyle.CardSelectedBg
                       : hovered ? MsrImGuiStyle.CardHoverBg
                       : MsrImGuiStyle.ChildBg;
            uint bdr = hovered || held
                ? MsrImGuiStyle.ToU32(MsrImGuiStyle.AccentCyan)
                : MsrImGuiStyle.ToU32(MsrImGuiStyle.Border);
            Vector4 glyphCol = hovered || held ? MsrImGuiStyle.AccentCyan : MsrImGuiStyle.TextMuted;

            dl.AddRectFilled(pos, max, MsrImGuiStyle.ToU32(bg), 4f);
            dl.AddRect(pos, max, bdr, 4f, 0, hovered ? 1.25f : 1.0f);

            Vector2 qSize = ImGui.CalcTextSize("?");
            Vector2 qPos = new Vector2(
                Mathf.Floor(pos.x + (sz - qSize.x) * 0.5f),
                Mathf.Floor(pos.y + (sz - qSize.y) * 0.5f));
            dl.AddText(qPos, MsrImGuiStyle.ToU32(glyphCol), "?");

            if (hovered && MsrUiRuntime.CursorVisible)
            {
                MsrGuideTopic t = MsrGuideCatalog.FindTopic(topic);
                string hint = !string.IsNullOrEmpty(customHint)
                    ? customHint
                    : $"Handbook: {t.Title} — {t.Subtitle}";
                MsrImGuiWidgets.SetHoverHint(hint, MsrHintTone.Info, "HANDBOOK");
            }

            if (clicked && ctx != null)
                ctx.GuidePopup.Open(topic);
            return clicked;
        }
    }
}
