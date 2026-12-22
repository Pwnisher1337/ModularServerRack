using System;
using System.Collections.Generic;
using ImGuiNET;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Built-in Datacenter Operations Handbook / Internal Wiki (<see cref="IMsrPopupWindow"/>).
    /// Any contextual <c>[?]</c> help button in the Console jumps directly to its matching topic here,
    /// explaining what the concept is, why real-world IT / datacenter engineers design it that way,
    /// and the exact in-game numbers &amp; operator tips.
    /// </summary>
    internal sealed class MsrGuidePopup : IMsrPopupWindow
    {
        private bool _isOpen;
        private int _focusVersion;
        private MsrGuideTopicId _activeTopicId = MsrGuideTopicId.ZfsHierarchy;
        private string _searchInput = string.Empty;
        private bool _resetScrollPending;

        private readonly List<MsrGuideTopicId> _history = new List<MsrGuideTopicId>(16);

        public string WindowId => "MsrGuidePopup";
        public bool IsOpen => _isOpen;
        public int FocusVersion => _focusVersion;

        public void Close()
        {
            _isOpen = false;
        }

        public bool TryHandleEscape()
        {
            if (!_isOpen) return false;
            Close();
            return true;
        }

        public void Open(MsrGuideTopicId topicId)
        {
            MsrGuideTopicId resolved = topicId != MsrGuideTopicId.None ? topicId : MsrGuideTopicId.HardwareOverview;
            if (_isOpen && _activeTopicId != resolved)
                PushHistory(_activeTopicId);
            _activeTopicId = resolved;
            _searchInput = string.Empty;
            _resetScrollPending = true;
            _isOpen = true;
            _focusVersion++;
        }

        public void Toggle(MsrGuideTopicId defaultTopicId)
        {
            if (_isOpen)
                Close();
            else
                Open(defaultTopicId);
        }

        private void NavigateTo(MsrGuideTopicId nextId)
        {
            if (nextId == MsrGuideTopicId.None || nextId == _activeTopicId) return;
            PushHistory(_activeTopicId);
            _activeTopicId = nextId;
            _resetScrollPending = true;
        }

        private void PushHistory(MsrGuideTopicId id)
        {
            if (id == MsrGuideTopicId.None) return;
            if (_history.Count > 0 && _history[_history.Count - 1] == id) return;
            if (_history.Count >= 24)
                _history.RemoveAt(0);
            _history.Add(id);
        }

        public void Draw(MsrConsoleContext ctx)
        {
            if (!_isOpen) return;

            float sw = MsrUiRuntime.ScreenWidth;
            float sh = MsrUiRuntime.ScreenHeight;
            float w = Mathf.Clamp(1240f, 780f, sw * 0.92f);
            float h = Mathf.Clamp(820f, 540f, sh * 0.90f);

            ImGui.SetNextWindowSize(new Vector2(w, h), ImGuiCond.Appearing);
            ImGui.SetNextWindowPos(new Vector2((sw - w) * 0.5f, (sh - h) * 0.5f), ImGuiCond.Appearing);
            ImGui.SetNextWindowSizeConstraints(new Vector2(720f, 480f), new Vector2(sw * 0.95f, sh * 0.94f));

            bool keepOpen = _isOpen;
            bool expanded = ImGui.Begin(
                "Datacenter Handbook & IT Concept Guide###MsrGuidePopup",
                ref keepOpen,
                ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
            try
            {
                if (!keepOpen)
                {
                    Close();
                    return;
                }
                if (!expanded) return;

                MsrImGuiWidgets.BeginConsoleFrameHints();
                DrawBody();
            }
            finally
            {
                ImGui.End();
            }
        }

        private void DrawBody()
        {
            float footerH = ImGui.GetFrameHeight() + 18f;
            float bodyH = Mathf.Max(200f, ImGui.GetContentRegionAvail().y - footerH);
            float totalW = ImGui.GetContentRegionAvail().x;
            float navW = Mathf.Clamp(Mathf.Floor(totalW * 0.27f), 275f, 340f);

            // --- LEFT PANE: Searchable Topic Index ---
            if (ImGui.BeginChild("##GuideNavPane", new Vector2(navW, bodyH), true))
            {
                DrawNavigationSidebar();
            }
            ImGui.EndChild();

            ImGui.SameLine();

            // --- RIGHT PANE: Structured Concept Reading View ---
            MsrGuideTopic active = MsrGuideCatalog.FindTopic(_activeTopicId);
            if (ImGui.BeginChild("##GuideContentPane", new Vector2(0f, bodyH), true))
            {
                if (_resetScrollPending)
                {
                    ImGui.SetScrollY(0f);
                    _resetScrollPending = false;
                }
                DrawTopicContent(active);
            }
            ImGui.EndChild();

            ImGui.Separator();
            ImGui.Spacing();
            DrawFooterBar(active);
        }

        private void DrawNavigationSidebar()
        {
            float availW = ImGui.GetContentRegionAvail().x;
            bool hasQuery = !string.IsNullOrWhiteSpace(_searchInput);
            float clrW = hasQuery ? (MsrImGuiWidgets.MeasureButtonWidth("X##GuideClr") + 4f) : 0f;
            MsrImGuiWidgets.InputTextWithPlaceholder(
                "##GuideSearch",
                ref _searchInput,
                40,
                "Search topics...",
                Mathf.Max(100f, availW - clrW));
            if (hasQuery)
            {
                ImGui.SameLine(0f, 4f);
                if (MsrImGuiWidgets.Button("X##GuideClr", MsrImGuiStyle.ToneDark))
                    _searchInput = string.Empty;
            }

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            string query = (_searchInput ?? string.Empty).Trim();
            int totalMatches = 0;

            if (ImGui.BeginChild("##GuideNavList", Vector2.zero, false))
            {
                for (int ci = 0; ci < MsrGuideCatalog.Categories.Length; ci++)
                {
                    MsrGuideCategory cat = MsrGuideCatalog.Categories[ci];
                    bool anyInCat = false;
                    for (int ti = 0; ti < MsrGuideCatalog.AllTopics.Length; ti++)
                    {
                        MsrGuideTopic t = MsrGuideCatalog.AllTopics[ti];
                        if (t.Category == cat && MatchesSearch(t, query))
                        {
                            anyInCat = true;
                            break;
                        }
                    }
                    if (!anyInCat) continue;

                    if (totalMatches > 0)
                    {
                        ImGui.Spacing();
                        ImGui.Spacing();
                    }

                    Vector4 catCol = GetCategoryAccent(cat);
                    DrawBoldText(catCol, MsrGuideCatalog.GetCategoryTitle(cat));
                    ImGui.Spacing();

                    for (int ti = 0; ti < MsrGuideCatalog.AllTopics.Length; ti++)
                    {
                        MsrGuideTopic t = MsrGuideCatalog.AllTopics[ti];
                        if (t.Category != cat || !MatchesSearch(t, query)) continue;
                        totalMatches++;

                        bool isActive = t.Id == _activeTopicId;
                        if (DrawNavTopicRow(t.ShortNavTitle, isActive, catCol, ti))
                            NavigateTo(t.Id);
                    }
                }

                if (totalMatches == 0)
                {
                    ImGui.Spacing();
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, $"No topics match '{query}'.");
                }
            }
            ImGui.EndChild();
        }

        private static bool DrawNavTopicRow(string label, bool active, Vector4 accent, int idx)
        {
            float w = ImGui.GetContentRegionAvail().x;
            float h = Mathf.Ceil(MsrImGuiWidgets.LineHeight + 10f);
            Vector2 pos = ImGui.GetCursorScreenPos();
            Vector2 max = pos + new Vector2(w, h);
            bool clicked = ImGui.InvisibleButton($"##GuideNav_{idx}", new Vector2(w, h));
            bool hovered = ImGui.IsItemHovered();

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            if (active)
            {
                dl.AddRectFilled(pos, max, MsrImGuiStyle.WithAlpha(accent, 0.16f), 4f);
                dl.AddRectFilled(pos + new Vector2(0f, 3f), new Vector2(pos.x + 3.5f, max.y - 3f), MsrImGuiStyle.ToU32(accent), 2f);
            }
            else if (hovered)
            {
                dl.AddRectFilled(pos, max, MsrImGuiStyle.ToU32(MsrImGuiStyle.CardHoverBg), 4f);
            }

            Vector4 txtCol = active ? accent : (hovered ? MsrImGuiStyle.TextPrimary : MsrImGuiStyle.TextSecondary);
            string shown = MsrImGuiWidgets.TruncateToWidth(label, Mathf.Max(60f, w - 18f));
            dl.AddText(new Vector2(pos.x + 11f, pos.y + 5f), MsrImGuiStyle.ToU32(txtCol), shown);
            return clicked;
        }

        private void DrawTopicContent(MsrGuideTopic topic)
        {
            if (topic == null) return;

            Vector4 catAccent = GetCategoryAccent(topic.Category);
            float availW = Mathf.Max(240f, ImGui.GetContentRegionAvail().x - 8f);

            // Header: Category pill + Native Heading Title + Subtitle
            MsrKit.Tag(MsrGuideCatalog.GetCategoryTitle(topic.Category), catAccent);
            ImGui.Spacing();

            DrawHeadingText(MsrImGuiStyle.TextPrimary, topic.Title, availW);
            ImGui.PushTextWrapPos(ImGui.GetCursorPos().x + availW);
            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextSecondary, topic.Subtitle);
            ImGui.PopTextWrapPos();

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            // 1. WHAT IT IS
            MsrImGuiWidgets.FramedCard(
                "GuideWhatCard",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.BorderSubtle,
                MsrImGuiStyle.AccentCyan,
                3.5f,
                padR =>
                {
                    float w = Mathf.Max(180f, ImGui.GetContentRegionAvail().x - padR);
                    DrawBoldText(MsrImGuiStyle.AccentCyan, "WHAT IT IS");
                    ImGui.Spacing();
                    ImGui.PushTextWrapPos(ImGui.GetCursorPos().x + w);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, topic.WhatItIs);
                    ImGui.PopTextWrapPos();
                });

            ImGui.Spacing();

            // 2. WHY REAL IT DOES IT THIS WAY
            MsrImGuiWidgets.FramedCard(
                "GuideWhyCard",
                MsrImGuiStyle.CardBg,
                MsrImGuiStyle.BorderSubtle,
                MsrImGuiStyle.AccentOrange,
                3.5f,
                padR =>
                {
                    float w = Mathf.Max(180f, ImGui.GetContentRegionAvail().x - padR);
                    DrawBoldText(MsrImGuiStyle.AccentOrange, "WHY REAL IT DOES IT THIS WAY");
                    ImGui.Spacing();
                    ImGui.PushTextWrapPos(ImGui.GetCursorPos().x + w);
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, topic.WhyRealItDoesThis);
                    ImGui.PopTextWrapPos();
                });

            ImGui.Spacing();

            // 3. IN-GAME RULES & NUMBERS
            if (topic.InGameSpecs.Length > 0)
            {
                MsrImGuiWidgets.FramedCard(
                    "GuideSpecsCard",
                    MsrImGuiStyle.CardBg,
                    MsrImGuiStyle.BorderSubtle,
                    catAccent,
                    3.5f,
                    padR =>
                    {
                        float w = Mathf.Max(180f, ImGui.GetContentRegionAvail().x - padR);
                        DrawBoldText(catAccent, "IN-GAME RULES & NUMBERS");
                        ImGui.Spacing();

                        float labelW = 180f;
                        for (int i = 0; i < topic.InGameSpecs.Length; i++)
                        {
                            float lw = ImGui.CalcTextSize(topic.InGameSpecs[i].Label).x + 18f;
                            if (lw > labelW) labelW = lw;
                        }
                        labelW = Mathf.Min(labelW, w * 0.36f);
                        float valXOffset = labelW + 10f;
                        float valWrapW = Mathf.Max(120f, w - valXOffset);

                        for (int i = 0; i < topic.InGameSpecs.Length; i++)
                        {
                            MsrGuideSpecRow row = topic.InGameSpecs[i];
                            if (i > 0)
                                ImGui.Spacing();

                            float startX = ImGui.GetCursorPos().x;
                            MsrImGuiWidgets.TextEllipsis(MsrImGuiStyle.TextMuted, row.Label, labelW);
                            ImGui.SameLine();
                            ImGui.SetCursorPosX(startX + valXOffset);
                            ImGui.PushTextWrapPos(startX + valXOffset + valWrapW);
                            MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, row.Value);
                            ImGui.PopTextWrapPos();
                        }
                    });
                ImGui.Spacing();
            }

            // 4. FIELD TIP
            if (!string.IsNullOrEmpty(topic.FieldTip))
            {
                MsrKit.Callout("##GuideFieldTip", MsrTone.Ok, "OPERATOR FIELD TIP", topic.FieldTip);
                ImGui.Spacing();
            }

            // 5. RELATED TOPICS (clickable wiki links)
            if (topic.RelatedTopics.Length > 0)
            {
                ImGui.Spacing();
                MsrKit.CellAlignText();
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "See also:");
                float curLineRight = ImGui.GetCursorPos().x + ImGui.CalcTextSize("See also:").x + 10f;
                float maxLineW = availW;

                for (int i = 0; i < topic.RelatedTopics.Length; i++)
                {
                    MsrGuideTopic rel = MsrGuideCatalog.FindTopic(topic.RelatedTopics[i]);
                    if (rel == null || rel.Id == topic.Id) continue;

                    string btnLbl = $"{rel.ShortNavTitle} ->##GuideRel_{i}";
                    float btnW = MsrImGuiWidgets.MeasureButtonWidth(btnLbl);
                    if (curLineRight + btnW + 6f <= maxLineW)
                    {
                        ImGui.SameLine(0f, 6f);
                        curLineRight += btnW + 6f;
                    }
                    else
                    {
                        curLineRight = btnW;
                    }

                    if (MsrImGuiWidgets.Button(btnLbl, MsrImGuiStyle.ToneDark))
                        NavigateTo(rel.Id);
                    if (ImGui.IsItemHovered())
                        MsrImGuiWidgets.SetHoverHint($"Jump to: {rel.Title} — {rel.Subtitle}", MsrHintTone.Info, "HANDBOOK");
                }
            }
        }

        private void DrawFooterBar(MsrGuideTopic active)
        {
            int curIdx = 0;
            for (int i = 0; i < MsrGuideCatalog.AllTopics.Length; i++)
            {
                if (MsrGuideCatalog.AllTopics[i].Id == active.Id)
                {
                    curIdx = i;
                    break;
                }
            }

            bool hasBack = _history.Count > 0;
            if (!hasBack) ImGui.BeginDisabled(true);
            if (MsrImGuiWidgets.Button("< Back##GuideBack", MsrImGuiStyle.ToneDark) && hasBack)
            {
                MsrGuideTopicId prev = _history[_history.Count - 1];
                _history.RemoveAt(_history.Count - 1);
                _activeTopicId = prev;
                _resetScrollPending = true;
            }
            if (!hasBack) ImGui.EndDisabled();

            ImGui.SameLine(0f, 10f);
            bool hasPrev = curIdx > 0;
            if (!hasPrev) ImGui.BeginDisabled(true);
            if (MsrImGuiWidgets.Button("Prev##GuidePrev", MsrImGuiStyle.ToneDark) && hasPrev)
                NavigateTo(MsrGuideCatalog.AllTopics[curIdx - 1].Id);
            if (!hasPrev) ImGui.EndDisabled();

            ImGui.SameLine(0f, 4f);
            bool hasNext = curIdx < MsrGuideCatalog.AllTopics.Length - 1;
            if (!hasNext) ImGui.BeginDisabled(true);
            if (MsrImGuiWidgets.Button("Next##GuideNext", MsrImGuiStyle.ToneDark) && hasNext)
                NavigateTo(MsrGuideCatalog.AllTopics[curIdx + 1].Id);
            if (!hasNext) ImGui.EndDisabled();

            ImGui.SameLine(0f, 12f);
            MsrKit.CellAlignText();
            MsrImGuiWidgets.TextColored(
                MsrImGuiStyle.TextMuted,
                $"Topic {curIdx + 1} of {MsrGuideCatalog.AllTopics.Length}  ·  Press Esc to close");

            float closeW = MsrImGuiWidgets.MeasureButtonWidth("Close") + 6f;
            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(closeW, minGap: 8f);
            if (MsrImGuiWidgets.Button("Close##GuideClose", MsrImGuiStyle.TonePrimary))
                Close();
        }

        private static bool MatchesSearch(MsrGuideTopic topic, string query)
        {
            if (string.IsNullOrEmpty(query)) return true;
            return ContainsIgnoreCase(topic.Title, query) ||
                   ContainsIgnoreCase(topic.ShortNavTitle, query) ||
                   ContainsIgnoreCase(topic.Subtitle, query) ||
                   ContainsIgnoreCase(topic.SearchKeywords, query) ||
                   ContainsIgnoreCase(topic.WhatItIs, query) ||
                   ContainsIgnoreCase(topic.WhyRealItDoesThis, query);
        }

        private static bool ContainsIgnoreCase(string haystack, string needle)
        {
            return !string.IsNullOrEmpty(haystack) &&
                   haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static Vector4 GetCategoryAccent(MsrGuideCategory cat)
        {
            switch (cat)
            {
                case MsrGuideCategory.HardwareAndCooling: return MsrImGuiStyle.AccentOrange;
                case MsrGuideCategory.ComputeAndHa:       return MsrImGuiStyle.UnitCompute;
                case MsrGuideCategory.OpenZfsStorage:     return MsrImGuiStyle.UnitStorage;
                case MsrGuideCategory.NetworkingAndSdn:   return MsrImGuiStyle.UnitNetwork;
                case MsrGuideCategory.ContractsAndMarket: return MsrImGuiStyle.StatusOk;
                case MsrGuideCategory.FreightAndResearch: return MsrImGuiStyle.AccentCyan;
                default:                                  return MsrImGuiStyle.AccentCyan;
            }
        }

        private static void DrawBoldText(Vector4 color, string text)
        {
            bool pushed = MsrImGuiFonts.TryGetFont(MsrFontKind.Bold, text, out ImFontPtr font, out _);
            if (pushed) ImGui.PushFont(font);
            MsrImGuiWidgets.TextColored(color, text);
            if (pushed) ImGui.PopFont();
        }

        private static void DrawHeadingText(Vector4 color, string text, float wrapWidth)
        {
            bool pushed = MsrImGuiFonts.TryGetFont(MsrFontKind.Heading, text, out ImFontPtr font, out _);
            if (pushed) ImGui.PushFont(font);
            ImGui.PushTextWrapPos(ImGui.GetCursorPos().x + wrapWidth);
            MsrImGuiWidgets.TextColored(color, text);
            ImGui.PopTextWrapPos();
            if (pushed) ImGui.PopFont();
        }
    }
}
