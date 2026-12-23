using System.Collections.Generic;
using ImGuiNET;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Developer-only "UI Kit" gallery: renders every design token and shared component in all
    /// its states so the readability pass can be judged side by side, at any resolution.
    /// Opened from the Perf Diagnostics popup in-game (needs EnablePerfDiagnostics), and from
    /// the UiPreview tool (toolbar "UI Kit" button, or the 00_Gallery_* capture shots).
    /// Not performance-sensitive: it is never visible during normal play.
    /// </summary>
    internal sealed class MsrComponentGalleryPopup : IMsrPopupWindow
    {
        internal enum Page
        {
            Tokens = 0,
            Typography = 1,
            Components = 2,
            Display = 3
        }

        private static readonly string[] PageLabels = { "Tokens", "Typography", "Navigation & Controls", "Data Display" };

        private static readonly MsrTone[] AllTones =
        {
            MsrTone.Neutral, MsrTone.Info, MsrTone.Ok, MsrTone.Warn, MsrTone.Danger, MsrTone.Brand, MsrTone.Special
        };

        private static readonly string[] ToneUsage =
        {
            "Metadata tags, inactive things. Default for anything that is not a status.",
            "Links, informational notes, primary data series.",
            "Healthy / online / passed.",
            "Needs attention soon (degraded, expiring, near capacity).",
            "Broken, failed, offline, money lost.",
            "Selected tab or item, the one primary action in a view. Never a warning.",
            "R&D and other rare categories."
        };

        private bool _isOpen;
        private int _focusVersion;
        private Page _page;

        // Demo state for interactive samples
        private bool _demoCollapsed;
        private string _demoSearch = string.Empty;
        private int _demoSelectedCard;
        private int _demoTab = 3;
        private int _demoSubTab = 1;
        private int _demoChip;
        private bool _demoChipToggle = true;
        private bool _demoGhostOn;
        private int _demoTile = 1;
        private MsrRingSeries _demoSeries;
        private List<MsrChecklistRow> _demoChecklist;

        public string WindowId => "MsrComponentGalleryPopup";
        public bool IsOpen => _isOpen;
        public int FocusVersion => _focusVersion;

        /// <summary>When true the gallery fills the screen (used by UiPreview captures).</summary>
        public bool PinFullscreen { get; set; }

        public Page CurrentPage
        {
            get => _page;
            set => _page = value;
        }

        public void Open()
        {
            _isOpen = true;
            _focusVersion++;
        }

        public void Close() => _isOpen = false;

        public void Toggle()
        {
            _isOpen = !_isOpen;
            if (_isOpen) _focusVersion++;
        }

        public void Draw(MsrConsoleContext ctx)
        {
            if (!_isOpen) return;

            float sw = MsrUiRuntime.ScreenWidth;
            float sh = MsrUiRuntime.ScreenHeight;
            if (PinFullscreen)
            {
                ImGui.SetNextWindowPos(new Vector2(4f, 4f), ImGuiCond.Always);
                ImGui.SetNextWindowSize(new Vector2(sw - 8f, sh - 8f), ImGuiCond.Always);
            }
            else
            {
                float w = Mathf.Clamp(sw * 0.80f, 900f, sw - 40f);
                float h = Mathf.Clamp(sh * 0.86f, 560f, sh - 40f);
                ImGui.SetNextWindowSize(new Vector2(w, h), ImGuiCond.FirstUseEver);
                ImGui.SetNextWindowPos(new Vector2((sw - w) * 0.5f, (sh - h) * 0.5f), ImGuiCond.FirstUseEver);
            }

            bool keepOpen = _isOpen;
            ImGuiWindowFlags flags = ImGuiWindowFlags.NoSavedSettings;
            if (PinFullscreen) flags |= ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse;

            bool expanded = ImGui.Begin("UI Kit Gallery  —  Modular Server Rack###MsrComponentGalleryPopup", ref keepOpen, flags);
            if (!keepOpen)
            {
                _isOpen = false;
                ImGui.End();
                return;
            }
            if (expanded)
            {
                MsrImGuiWidgets.BeginConsoleFrameHints();
                DrawPageSwitcher();
                ImGui.Separator();

                float footerH = MsrImGuiWidgets.LineHeight + MsrImGuiStyle.Space3;
                float bodyH = Mathf.Max(200f, ImGui.GetContentRegionAvail().y - footerH);
                if (ImGui.BeginChild("##GalleryBody", new Vector2(0f, bodyH), false))
                {
                    switch (_page)
                    {
                        case Page.Tokens: DrawTokensPage(); break;
                        case Page.Typography: DrawTypographyPage(); break;
                        case Page.Display: DrawDisplayPage(); break;
                        default: DrawComponentsPage(); break;
                    }
                }
                ImGui.EndChild();

                ImGui.Separator();
                if (!MsrImGuiWidgets.DrawHoverHintLine(ImGui.GetContentRegionAvail().x))
                    MsrImGuiWidgets.Text(MsrTextRole.Hint, "Hover a sample to see its hint here (the console routes hover info to this bar, not floating tooltips).");
            }
            ImGui.End();
        }

        private void DrawPageSwitcher()
        {
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 2f);
            MsrNav.SubTabsBegin("##GalPages");
            for (int i = 0; i < PageLabels.Length; i++)
            {
                if (i > 0) ImGui.SameLine();
                if (MsrNav.SubTab(PageLabels[i] + "##GalPage" + i, (int)_page == i))
                    _page = (Page)i;
            }
            MsrNav.SubTabsEnd();

            ImGui.SameLine(0f, MsrImGuiStyle.Space4);
            string res = $"{MsrUiRuntime.ScreenWidth:F0}x{MsrUiRuntime.ScreenHeight:F0} · base font {ImGui.GetFontSize():F1}px";
            MsrImGuiWidgets.AlignRight(ImGui.CalcTextSize(res).x, minGap: MsrImGuiStyle.Space2);
            MsrImGuiWidgets.Text(MsrTextRole.Label, res);
        }

        // =====================================================================
        // PAGE 1: TOKENS
        // =====================================================================
        private void DrawTokensPage()
        {
            if (!ImGui.BeginTable("##GalTokens", 2, ImGuiTableFlags.SizingStretchSame | ImGuiTableFlags.PadOuterX))
                return;
            ImGui.TableNextRow();

            // ---- Left: semantic color roles
            ImGui.TableSetColumnIndex(0);
            MsrImGuiWidgets.SectionHeader("COLOR ROLES (MsrTone)", "pick by meaning, not by look");
            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space1));
            for (int i = 0; i < AllTones.Length; i++)
                DrawToneRow(AllTones[i], ToneUsage[i]);

            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space2));
            MsrImGuiWidgets.InfoBox(
                "GalBrandWarn",
                "Brand and Warn sit close together",
                "Orange (Brand) and amber (Warn) are only about 20° of hue apart, and today orange is also used for warnings, storage, Tier 3 and buttons. "
                + "The rule from here on: orange means 'selected / primary', amber means 'needs attention'. Phase 1 decides whether Warn also shifts further toward yellow.",
                MsrImGuiStyle.StatusWarn,
                "CHECK");

            // ---- Right: surfaces, text, tiers, spacing
            ImGui.TableSetColumnIndex(1);
            MsrImGuiWidgets.SectionHeader("SURFACES", "back to front");
            DrawSwatchRow("WindowBg", MsrImGuiStyle.WindowBg, "ChildBg", MsrImGuiStyle.ChildBg, "CardBg", MsrImGuiStyle.CardBg, "FrameBg", MsrImGuiStyle.FrameBg);
            DrawSwatchRow("CardHover", MsrImGuiStyle.CardHoverBg, "CardSelected", MsrImGuiStyle.CardSelectedBg, "TableHdr", MsrImGuiStyle.TableHdrBg, "Border", MsrImGuiStyle.Border);

            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space2));
            MsrImGuiWidgets.SectionHeader("TEXT COLORS");
            DrawSwatchRow("TextPrimary", MsrImGuiStyle.TextPrimary, "TextSecondary", MsrImGuiStyle.TextSecondary, "TextMuted", MsrImGuiStyle.TextMuted, null, default);

            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space2));
            MsrImGuiWidgets.SectionHeader("CATEGORY COLORS", "tiers and unit kinds");
            DrawSwatchRow("Tier 1", MsrImGuiStyle.Tier1, "Tier 2", MsrImGuiStyle.Tier2, "Tier 3", MsrImGuiStyle.Tier3, "Tier 4", MsrImGuiStyle.Tier4);
            DrawSwatchRow("Compute", MsrImGuiStyle.UnitCompute, "Storage", MsrImGuiStyle.UnitStorage, "Network", MsrImGuiStyle.UnitNetwork, "Blank", MsrImGuiStyle.UnitBlank);

            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space2));
            MsrImGuiWidgets.SectionHeader("SPACING & RADIUS", "MsrImGuiStyle.Space1..5 / Radius*");
            DrawSpacingScale();

            ImGui.EndTable();
        }

        private static void DrawToneRow(MsrTone tone, string usage)
        {
            Vector4 col = MsrImGuiStyle.ToneColor(tone);
            float lineH = MsrImGuiWidgets.LineHeight;
            ImDrawListPtr dl = ImGui.GetWindowDrawList();

            ImGui.PushID((int)tone);
            Vector2 p = ImGui.GetCursorScreenPos();
            float sw = lineH + 6f;
            dl.AddRectFilled(p, p + new Vector2(sw, sw), MsrImGuiStyle.ToU32(col), MsrImGuiStyle.RadiusSm);
            ImGui.Dummy(new Vector2(sw, sw));

            ImGui.SameLine(0f, MsrImGuiStyle.Space2);
            ImGui.BeginGroup();
            MsrImGuiWidgets.Text(MsrTextRole.Title, tone.ToString());
            MsrImGuiWidgets.Text(MsrTextRole.Label, usage);
            ImGui.EndGroup();

            // Samples, right-aligned: badge + filled button
            string badge = tone.ToString().ToUpperInvariant();
            string btn = "Action##GalToneBtn";
            float samplesW = MsrImGuiWidgets.MeasureBadgeWidth(badge) + MsrImGuiStyle.Space2 + MsrImGuiWidgets.MeasureButtonWidth("Action");
            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(samplesW, minGap: MsrImGuiStyle.Space2);
            MsrImGuiWidgets.Badge(badge, col);
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint("Badge(text, ToneColor(MsrTone." + tone + "))", MsrHintTone.Metric, "API");
            ImGui.SameLine(0f, MsrImGuiStyle.Space2);
            MsrImGuiWidgets.Button(btn, MsrImGuiStyle.ToneButton(tone));
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint("Button(label, ToneButton(MsrTone." + tone + "))", MsrHintTone.Metric, "API");

            ImGui.PopID();
            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space1));
        }

        private static void DrawSwatchRow(string n0, Vector4 c0, string n1, Vector4 c1, string n2, Vector4 c2, string n3, Vector4 c3)
        {
            float avail = ImGui.GetContentRegionAvail().x;
            float cellW = Mathf.Floor((avail - MsrImGuiStyle.Space2 * 3f) / 4f);
            DrawSwatch(n0, c0, cellW);
            ImGui.SameLine(0f, MsrImGuiStyle.Space2);
            DrawSwatch(n1, c1, cellW);
            ImGui.SameLine(0f, MsrImGuiStyle.Space2);
            DrawSwatch(n2, c2, cellW);
            if (n3 != null)
            {
                ImGui.SameLine(0f, MsrImGuiStyle.Space2);
                DrawSwatch(n3, c3, cellW);
            }
            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space1));
        }

        private static void DrawSwatch(string name, Vector4 col, float w)
        {
            float lineH = MsrImGuiWidgets.LineHeight;
            float h = lineH * 2f + MsrImGuiStyle.Space3;
            Vector2 p = ImGui.GetCursorScreenPos();
            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            dl.AddRectFilled(p, p + new Vector2(w, h), MsrImGuiStyle.ToU32(col), MsrImGuiStyle.RadiusMd);
            dl.AddRect(p, p + new Vector2(w, h), MsrImGuiStyle.ToU32(MsrImGuiStyle.BorderSubtle), MsrImGuiStyle.RadiusMd, 1f);

            // Pick readable label color for the swatch brightness
            float lum = col.x * 0.299f + col.y * 0.587f + col.z * 0.114f;
            Vector4 txt = lum > 0.45f ? new Vector4(0.06f, 0.08f, 0.10f, 1f) : MsrImGuiStyle.TextPrimary;
            string label = MsrImGuiWidgets.TruncateToWidth(name, w - MsrImGuiStyle.Space3);
            dl.AddText(p + new Vector2(MsrImGuiStyle.Space2, h - lineH - MsrImGuiStyle.Space1), MsrImGuiStyle.ToU32(txt), label);
            ImGui.Dummy(new Vector2(w, h));
        }

        private static void DrawSpacingScale()
        {
            float[] steps = { MsrImGuiStyle.Space1, MsrImGuiStyle.Space2, MsrImGuiStyle.Space3, MsrImGuiStyle.Space4, MsrImGuiStyle.Space5 };
            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            float lineH = MsrImGuiWidgets.LineHeight;
            for (int i = 0; i < steps.Length; i++)
            {
                if (i > 0) ImGui.SameLine(0f, MsrImGuiStyle.Space4);
                ImGui.BeginGroup();
                Vector2 p = ImGui.GetCursorScreenPos();
                dl.AddRectFilled(p + new Vector2(0f, 2f), p + new Vector2(steps[i], lineH - 2f), MsrImGuiStyle.ToU32(MsrImGuiStyle.AccentCyan), 1f);
                ImGui.Dummy(new Vector2(Mathf.Max(steps[i], 8f), lineH));
                MsrImGuiWidgets.Text(MsrTextRole.Label, "Space" + (i + 1) + " " + steps[i].ToString("F0"));
                ImGui.EndGroup();
            }

            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space2));
            float[] radii = { MsrImGuiStyle.RadiusSm, MsrImGuiStyle.RadiusMd, MsrImGuiStyle.RadiusLg };
            string[] names = { "RadiusSm", "RadiusMd", "RadiusLg" };
            for (int i = 0; i < radii.Length; i++)
            {
                if (i > 0) ImGui.SameLine(0f, MsrImGuiStyle.Space4);
                ImGui.BeginGroup();
                Vector2 p = ImGui.GetCursorScreenPos();
                dl.AddRectFilled(p, p + new Vector2(72f, lineH + 10f), MsrImGuiStyle.ToU32(MsrImGuiStyle.CardBg), radii[i]);
                dl.AddRect(p, p + new Vector2(72f, lineH + 10f), MsrImGuiStyle.ToU32(MsrImGuiStyle.Border), radii[i], 1f);
                ImGui.Dummy(new Vector2(72f, lineH + 10f));
                MsrImGuiWidgets.Text(MsrTextRole.Label, names[i] + " " + radii[i].ToString("F0"));
                ImGui.EndGroup();
            }
        }

        // =====================================================================
        // PAGE 2: TYPOGRAPHY (text roles + scaled-number feasibility test)
        // =====================================================================
        private void DrawTypographyPage()
        {
            if (!ImGui.BeginTable("##GalType", 2, ImGuiTableFlags.SizingStretchSame | ImGuiTableFlags.PadOuterX))
                return;
            ImGui.TableNextRow();

            ImGui.TableSetColumnIndex(0);
            MsrImGuiWidgets.SectionHeader("TEXT ROLES (MsrTextRole)", "Text(role, text)");
            DrawRoleRow(MsrTextRole.Label, "CPU LOAD · RACKS · Physical Host", "captions, column headers, KPI titles");
            DrawRoleRow(MsrTextRole.Body, "Greenhouse Sector 4 expansion needs more ingest.", "descriptive sentences");
            DrawRoleRow(MsrTextRole.Value, "16 / 16 VMs", "plain data");
            DrawRoleRow(MsrTextRole.Title, "Hydroponics Sensor Mesh", "card / panel headings");
            DrawRoleRow(MsrTextRole.Metric, "48,650 Cr", "KPI tile values (x" + MsrImGuiStyle.TypeMetric.ToString("F2") + ")");
            DrawRoleRow(MsrTextRole.Hero, "2.61 kW", "one headline number per view (x" + MsrImGuiStyle.TypeHero.ToString("F2") + ")");
            DrawRoleRow(MsrTextRole.Hint, "Click any cluster to inspect", "how-to text; prefer the hint bar");

            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space3));
            string atlasNote = MsrImGuiFonts.HasNativeFonts
                ? $"native {MsrImGuiFonts.LoadedFontName} ({MsrImGuiFonts.BoldSizePx:F0}/{MsrImGuiFonts.HeadingSizePx:F0}/{MsrImGuiFonts.MetricSizePx:F0}/{MsrImGuiFonts.HeroSizePx:F0}px)"
                : "fallback: stretched base font";
            MsrImGuiWidgets.SectionHeader("SCALE LADDER — NATIVE BAKED vs STRETCHED", atlasNote);
            float[] scales = { 1.0f, 1.15f, 1.30f, 1.65f, 2.0f };
            string[] scaleTags = { "Base", "Heading", "Metric", "Hero", "2x Demo" };
            ImDrawListPtr tdl = ImGui.GetWindowDrawList();
            ImFontPtr baseFont = ImGui.GetFont();
            float basePx = ImGui.GetFontSize();
            float scaleColX = Mathf.Max(112f, Mathf.Ceil(ImGui.CalcTextSize("x1.15 Heading").x) + MsrImGuiStyle.Space4);
            for (int i = 0; i < scales.Length; i++)
            {
                MsrImGuiWidgets.Text(MsrTextRole.Label, $"x{scales[i]:F2} {scaleTags[i]}");
                ImGui.SameLine(scaleColX);
                MsrImGuiWidgets.TextScaled(MsrImGuiStyle.TextPrimary, "48,650 Cr  2.61 kW  27.6°C  98%", scales[i]);
            }
            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space2));
            MsrImGuiWidgets.Text(MsrTextRole.Label, "Old stretched x1.65 (base atlas) vs New native x1.65 (baked Hero TTF):");
            Vector2 oldP = ImGui.GetCursorScreenPos();
            float oldH = Mathf.Ceil(basePx * 1.65f);
            tdl.AddText(baseFont, basePx * 1.65f, new Vector2(Mathf.Round(oldP.x), Mathf.Round(oldP.y)), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextSecondary), "OLD  48,650 Cr  2.61 kW");
            ImGui.Dummy(new Vector2(360f, oldH));
            MsrImGuiWidgets.TextScaled(MsrImGuiStyle.StatusOk, "NEW  48,650 Cr  2.61 kW", 1.65f);
            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space1));
            HintWrapped(MsrImGuiFonts.HasNativeFonts
                ? "Native baked fonts render at 1:1 pixels even under Stationeers' Point-filtered font atlas — zero jagged scaling on Titles, Metrics, and Hero numbers."
                : "Fallback mode: glyphs are stretched from the single baked font.");

            ImGui.TableSetColumnIndex(1);
            MsrImGuiWidgets.SectionHeader("KPI TILE: TODAY", "MsrImGuiWidgets.KpiStrip");
            MsrImGuiWidgets.KpiStrip(
                new MsrKpiItem("REVENUE & CREDITS", "48,650 Cr", "+1,794 Cr/hr · Mkt 1.04x", MsrImGuiStyle.AccentOrange),
                new MsrKpiItem("COMPUTE & VMs", "CPU 20% · RAM 8%", "16/16 Cust · 7 R&D · GPU 35%", MsrImGuiStyle.AccentCyan),
                new MsrKpiItem("POWER & THERMAL", "2.61 kW · 28°C", "Peak 3.55 kW · 39/48 U", MsrImGuiStyle.StatusOk));

            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space3));
            MsrImGuiWidgets.SectionHeader("STAT TILE", "MsrKit.StatTile");
            DrawDraftTileRow(compact: false);

            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space3));
            MsrImGuiWidgets.SectionHeader("STAT TILE, COMPACT", "for narrow panels / 720p");
            DrawDraftTileRow(compact: true);

            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space3));
            MsrImGuiWidgets.SectionHeader("MIXED SIZES ON ONE LINE");
            MsrImGuiWidgets.Text(MsrTextRole.Label, "CPU");
            ImGui.SameLine(0f, MsrImGuiStyle.Space2);
            MsrImGuiWidgets.Text(MsrTextRole.Metric, "20.4%", MsrImGuiStyle.AccentCyan);
            ImGui.SameLine(0f, MsrImGuiStyle.Space4);
            MsrImGuiWidgets.Text(MsrTextRole.Label, "RAM");
            ImGui.SameLine(0f, MsrImGuiStyle.Space2);
            MsrImGuiWidgets.Text(MsrTextRole.Metric, "8.2%", MsrImGuiStyle.AccentCyan);
            ImGui.SameLine(0f, MsrImGuiStyle.Space4);
            MsrImGuiWidgets.Text(MsrTextRole.Label, "Draw");
            ImGui.SameLine(0f, MsrImGuiStyle.Space2);
            MsrImGuiWidgets.Text(MsrTextRole.Metric, "2.6 kW", MsrImGuiStyle.StatusWarn);
            HintWrapped("Items top-align, so labels sit slightly high next to scaled values. MsrKit.StatTile and the KPI cards place each size themselves.");

            ImGui.EndTable();
        }

        private static void HintWrapped(string text)
        {
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().x);
            ImGui.PushStyleColor(ImGuiCol.Text, MsrImGuiStyle.TextRoleColor(MsrTextRole.Hint));
            ImGui.TextUnformatted(text); // honors the wrap pos; avoids printf-style '%' handling
            ImGui.PopStyleColor();
            ImGui.PopTextWrapPos();
        }

        private static void DrawRoleRow(MsrTextRole role, string sample, string note)
        {
            float roleColX = Mathf.Max(84f, Mathf.Ceil(ImGui.CalcTextSize("Metric").x) + MsrImGuiStyle.Space4);
            MsrImGuiWidgets.Text(MsrTextRole.Label, role.ToString());
            ImGui.SameLine(roleColX);
            ImGui.BeginGroup();
            MsrImGuiWidgets.Text(role, sample);
            Vector4 m = MsrImGuiStyle.TextMuted;
            MsrImGuiWidgets.TextColored(new Vector4(m.x, m.y, m.z, 0.75f), note);
            ImGui.EndGroup();
            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space1));
        }

        private static void DrawDraftTileRow(bool compact)
        {
            float gap = MsrImGuiStyle.Space2;
            float w = MsrKit.TileWidth(3, gap);
            MsrKit.StatTile("Credits", "48,650 Cr", "+1,794 Cr/hr", MsrTone.Brand, w, compact);
            ImGui.SameLine(0f, gap);
            MsrKit.StatTile("CPU load", "20%", "RAM 8% · GPU 35%", MsrTone.Info, w, compact);
            ImGui.SameLine(0f, gap);
            MsrKit.StatTile("Power", "2.61 kW", "Peak 3.55 kW", MsrTone.Ok, w, compact);
        }

        private void DrawComponentsPage()
        {
            EnsureDemoData();

            if (!ImGui.BeginTable("##GalComp", 2, ImGuiTableFlags.SizingStretchSame | ImGuiTableFlags.PadOuterX))
                return;
            ImGui.TableNextRow();

            // ---------------- Left column
            ImGui.TableSetColumnIndex(0);
            DrawNavigationSamples();

            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space2));
            MsrImGuiWidgets.SectionHeader("BUTTONS", "Button / ControlButton");
            MsrImGuiWidgets.Button("Primary##GalB1", MsrImGuiStyle.TonePrimary);
            ImGui.SameLine();
            MsrImGuiWidgets.Button("Dark##GalB2", MsrImGuiStyle.ToneDark);
            ImGui.SameLine();
            MsrImGuiWidgets.Button("Orange##GalB3", MsrImGuiStyle.ToneOrange);
            ImGui.SameLine();
            MsrImGuiWidgets.Button("Ok##GalB4", MsrImGuiStyle.ToneOk);
            ImGui.SameLine();
            MsrImGuiWidgets.Button("Danger##GalB5", MsrImGuiStyle.ToneDanger);
            ImGui.SameLine();
            MsrImGuiWidgets.ControlButton("Disabled##GalB6", MsrImGuiStyle.TonePrimary, disabled: true);

            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space2));
            MsrImGuiWidgets.SectionHeader("BADGES & CHIPS", "Badge / ChipButton");
            for (int i = 0; i < AllTones.Length; i++)
            {
                if (i > 0) ImGui.SameLine(0f, MsrImGuiStyle.Space1);
                MsrImGuiWidgets.Badge(AllTones[i].ToString().ToUpperInvariant(), MsrImGuiStyle.ToneColor(AllTones[i]));
            }
            MsrImGuiWidgets.ChipButton("##GalChip1", "Move", MsrImGuiStyle.AccentCyan);
            ImGui.SameLine(0f, MsrImGuiStyle.Space1);
            MsrImGuiWidgets.ChipButton("##GalChip2", "Drain", MsrImGuiStyle.AccentOrange);
            ImGui.SameLine(0f, MsrImGuiStyle.Space1);
            MsrImGuiWidgets.ChipButton("##GalChip3", "Loc", MsrImGuiStyle.StatusOff);
            ImGui.SameLine(0f, MsrImGuiStyle.Space1);
            MsrImGuiWidgets.ChipButton("##GalChip4", "Disabled", MsrImGuiStyle.AccentCyan, disabled: true);

            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space2));
            MsrImGuiWidgets.SectionHeader("SECTION HEADERS", "SectionHeader / BadgedSectionHeader");
            MsrImGuiWidgets.SectionHeader("ACTIVE CONTRACTS (4)", "Market 1.04x");
            MsrImGuiWidgets.BadgedSectionHeader("HOSTED VMs", "5 running · 17 TB", "SCALABLE", MsrImGuiStyle.AccentCyan, "Badge hint", MsrImGuiStyle.AccentCyan);

            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space2));
            MsrImGuiWidgets.SectionHeader("SELECTABLE CARDS", "SelectableCard");
            if (MsrImGuiWidgets.SelectableCard("GalCard0", "Hydroponics Sensor Mesh", "T2 LOW · DAY · COM-NOGPU · 5/5 VM", MsrImGuiStyle.StatusOk,
                    _demoSelectedCard == 0, "!SCALE UP", MsrImGuiStyle.StatusWarn, null, 0.55f, MsrImGuiStyle.StatusOk))
                _demoSelectedCard = 0;
            if (MsrImGuiWidgets.SelectableCard("GalCard1", "Low-Latency Clearing Feed", "T2 LOW · 24/7 · VLAN 10 · 4/4 VM", MsrImGuiStyle.StatusOk,
                    _demoSelectedCard == 1, "RENEW 1.4d", MsrImGuiStyle.AccentOrange, MsrImGuiStyle.AccentOrange, 0.92f, MsrImGuiStyle.StatusWarn))
                _demoSelectedCard = 1;
            if (MsrImGuiWidgets.SelectableCard("GalCard2", "Cryo Telemetry Archive", "T1 LOW · NIGHT · msr-01 · 3/3 VM", MsrImGuiStyle.StatusErr,
                    _demoSelectedCard == 2, "+263 Cr/hr", MsrImGuiStyle.StatusOk))
                _demoSelectedCard = 2;

            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space2));
            MsrImGuiWidgets.SectionHeader("GROUP HEADER & SEARCH", "CollapsibleGroupHeader / SearchInput");
            MsrImGuiWidgets.CollapsibleGroupHeader("GalGrp", "Mixed Groups", "3 · 2.49 kW", MsrImGuiStyle.AccentOrange, ref _demoCollapsed);
            MsrImGuiWidgets.SearchInput("GalSearch", ref _demoSearch, "Filter VM, contract, cluster...", 320f);

            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space2));
            MsrImGuiWidgets.SectionHeader("ACTION COMPONENT", "MsrKit.ActionBar & MsrKit.RowActions");
            MsrImGuiWidgets.Text(MsrTextRole.Label, "Header ActionBar (1 primary CTA + quiet ghost secondary actions, auto-overflows when narrow)");
            MsrKit.ActionBar(
                "##GalActBar",
                MsrAction.Ghost("##ga1", "Assign...", MsrTone.Info, hint: "Open batch cluster assignment."),
                MsrAction.Ghost("##ga2", _demoGhostOn ? "Stop Locate" : "Locate", MsrTone.Brand, active: _demoGhostOn),
                MsrAction.Ghost("##ga3", "Rename", MsrTone.Neutral),
                MsrAction.PrimaryBtn("##ga4", "Turn Rack OFF", MsrTone.Danger));
            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space1));
            MsrImGuiWidgets.Text(MsrTextRole.Label, "RowActions: inline (2) + smart '...' overflow menu  ·  or fully folded 'Actions' menu");
            int galRowAct = MsrKit.RowActions(
                "##GalRowAct",
                MsrAction.Ghost("##gr0", "Move", MsrTone.Info, hint: "Migrate VMs to a peer host."),
                MsrAction.Ghost("##gr1", "Drain", MsrTone.Warn, hint: "Enter graceful Maintenance Mode."),
                MsrAction.Ghost("##gr2", "Locate in 3D", MsrTone.Brand, active: _demoGhostOn),
                MsrAction.Danger("##gr3", "Remove from cluster", separatorBefore: true),
                maxInline: 2,
                overflowLabel: "...");
            if (galRowAct == 2) _demoGhostOn = !_demoGhostOn;
            ImGui.SameLine(0f, MsrImGuiStyle.Space4);
            MsrKit.RowActions(
                "##GalRowFold",
                MsrAction.Ghost("##gf0", "Move", MsrTone.Info),
                MsrAction.Ghost("##gf1", "Drain", MsrTone.Warn),
                MsrAction.Danger("##gf2", "Remove", separatorBefore: true),
                foldToMenu: true,
                overflowLabel: "Actions");

            // ---------------- Right column
            ImGui.TableSetColumnIndex(1);
            MsrImGuiWidgets.SectionHeader("BARS", "UsageBar / DualUsageBar (text on the bar)");
            MsrImGuiWidgets.UsageBar(0.20f, "CPU 20.4%", MsrImGuiStyle.AccentCyan);
            MsrImGuiWidgets.UsageBar(0.64f, "Term Progress: 6.2d / 14d (7.8d left) · +15% Maturity Bonus", MsrImGuiStyle.StatusOk);
            MsrImGuiWidgets.UsageBar(0.93f, "SAN 93% · near full", MsrImGuiStyle.StatusWarn);
            MsrImGuiWidgets.DualUsageBar(0.10f, 0.55f, "14 / 16 / 512 GB (live / reserved)", MsrImGuiStyle.AccentCyan);

            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space2));
            MsrImGuiWidgets.SectionHeader("SPARKLINE", "MsrImGuiCharts.Sparkline");
            MsrImGuiCharts.Sparkline("GalSpark", _demoSeries, MsrImGuiStyle.AccentCyan, ImGui.GetContentRegionAvail().x, 46f, 0f, 100f, "CPU 60s");

            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space2));
            MsrImGuiWidgets.SectionHeader("PIPELINE", "PipelineStepper");
            MsrImGuiWidgets.PipelineStepper("GalPipe",
                new MsrPipelineStep("1. Download", MsrPipelineStepState.Done, "24 GB WAN"),
                new MsrPipelineStep("2. Compute", MsrPipelineStepState.Active, "42% · 228 TB"),
                new MsrPipelineStep("3. Lab Upload", MsrPipelineStepState.Pending, "20 GB"),
                new MsrPipelineStep("4. Verify", MsrPipelineStepState.Error, "3m 54s"));

            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space2));
            MsrImGuiWidgets.SectionHeader("CALLOUT", "InfoBox");
            MsrImGuiWidgets.InfoBox("GalInfo", "Greenhouse Sector 4 expansion",
                "Telemetry ingest spike. +145 Cr/hr, no expiry. Approve when ready.",
                MsrImGuiStyle.StatusWarn, "SCALE-UP REQUEST");

            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space2));
            MsrImGuiWidgets.SectionHeader("TABLES", "KeyValueTable / StatusChecklistTable");
            MsrImGuiWidgets.KeyValueTable("GalKv", 160f,
                new MsrKeyValueRow("Starting Compute", "10 vCPU across 3 VMs", MsrImGuiStyle.TextPrimary),
                new MsrKeyValueRow("Memory (Strict 1:1)", "24 GB", MsrImGuiStyle.TextPrimary),
                new MsrKeyValueRow("Security Perimeter", "Firewall PIN required", MsrImGuiStyle.StatusWarn));
            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space1));
            MsrImGuiWidgets.StatusChecklistTable("GalChk", _demoChecklist);

            ImGui.EndTable();
        }

        private static readonly string[] DemoTabs =
        {
            "Overview##gt0", "Hardware (!2)##gt1", "MSR-VE (3)##gt2", "Contracts (4) [!1]##gt3"
        };
        private static readonly string[] DemoSubTabs = { "Health & Triage (!4)##gs0", "All VMs (23) [!3]##gs1", "Telemetry & Capacity##gs2" };
        private static readonly string[] DemoChips = { "All (23)##gc0", "Issues (!3)##gc1", "High Delay (0)##gc2", "Pinned (2)##gc3" };

        private void DrawNavigationSamples()
        {
            MsrImGuiWidgets.SectionHeader("NAVIGATION: MAIN TABS", "MsrNav.TabItem");
            MsrNav.TabRowBegin();
            for (int i = 0; i < DemoTabs.Length; i++)
            {
                if (i > 0) ImGui.SameLine(0f, 3f);
                if (MsrNav.TabItem(DemoTabs[i], _demoTab == i)) _demoTab = i;
            }
            ImGui.SameLine();
            float gw = MsrNav.MeasureGhostButton("Pin") + 2f + MsrNav.MeasureGhostButton("Close") + 4f;
            MsrNav.AlignTabRowButtons(gw);
            if (MsrNav.GhostButton("Pin##gg0", _demoGhostOn)) _demoGhostOn = !_demoGhostOn;
            MsrNav.SameLineInTabRow(2f);
            MsrNav.GhostButton("Close##gg1", hoverTone: MsrTone.Danger);
            MsrNav.TabRowEnd();

            MsrImGuiWidgets.SectionHeader("NAVIGATION: SUB-TABS", "MsrNav.SubTabsBegin / SubTab / SubTabsEnd");
            ImGui.Dummy(new Vector2(0f, 2f));
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 2f);
            MsrNav.SubTabsBegin("##GalSub");
            for (int i = 0; i < DemoSubTabs.Length; i++)
            {
                if (i > 0) ImGui.SameLine();
                if (MsrNav.SubTab(DemoSubTabs[i], _demoSubTab == i)) _demoSubTab = i;
            }
            MsrNav.SubTabsEnd();
            ImGui.Dummy(new Vector2(0f, 2f));

            MsrImGuiWidgets.SectionHeader("NAVIGATION: FILTER CHIPS", "MsrNav.FilterChip");
            for (int i = 0; i < DemoChips.Length; i++)
            {
                if (i > 0) ImGui.SameLine(0f, MsrImGuiStyle.Space1);
                if (MsrNav.FilterChip(DemoChips[i], _demoChip == i)) _demoChip = i;
            }
            ImGui.SameLine(0f, MsrImGuiStyle.Space4);
            if (MsrNav.FilterChip("Include SAN##gct", _demoChipToggle)) _demoChipToggle = !_demoChipToggle;
            ImGui.SameLine(0f, MsrImGuiStyle.Space1);
            MsrNav.FilterChip("Disabled (0)##gcd", false, disabled: true);
        }

        // =====================================================================
        // PAGE 4: DATA DISPLAY (Phase 2, MsrKit)
        // =====================================================================
        private void DrawDisplayPage()
        {
            if (!ImGui.BeginTable("##GalDisp", 2, ImGuiTableFlags.SizingStretchSame | ImGuiTableFlags.PadOuterX))
                return;
            ImGui.TableNextRow();

            // ---------------- Left column
            ImGui.TableSetColumnIndex(0);
            MsrImGuiWidgets.SectionHeader("STATUS PILL", "MsrKit.StatusPill: state, one per entity");
            MsrKit.StatusPill("RUNNING", MsrTone.Ok);
            ImGui.SameLine(0f, MsrImGuiStyle.Space1);
            MsrKit.StatusPill("PROVISIONING", MsrTone.Info);
            ImGui.SameLine(0f, MsrImGuiStyle.Space1);
            MsrKit.StatusPill("SLA RISK", MsrTone.Warn);
            ImGui.SameLine(0f, MsrImGuiStyle.Space1);
            MsrKit.StatusPill("OFFLINE", MsrTone.Danger);
            ImGui.SameLine(0f, MsrImGuiStyle.Space1);
            MsrKit.StatusPill("IDLE", MsrTone.Neutral);
            ImGui.SameLine(0f, MsrImGuiStyle.Space1);
            MsrKit.StatusPill("R&D", MsrTone.Special);

            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space2));
            MsrImGuiWidgets.SectionHeader("TAGS: BEFORE / AFTER", "MsrKit.BeginTagRow / RowTag");
            MsrImGuiWidgets.Text(MsrTextRole.Label, "Before: every attribute is a coloured badge");
            MsrImGuiWidgets.Badge("T3", MsrImGuiStyle.GetTierVec(3));
            ImGui.SameLine();
            MsrImGuiWidgets.Badge("Low (3-8 VMs)", MsrImGuiStyle.AccentCyan);
            ImGui.SameLine();
            MsrImGuiWidgets.Badge("Financial Node", MsrImGuiStyle.TextSecondary);
            ImGui.SameLine();
            MsrImGuiWidgets.Badge("LATENCY-CRIT", MsrImGuiStyle.StatusErr);
            ImGui.SameLine();
            MsrImGuiWidgets.Badge("24/7", MsrImGuiStyle.TextSecondary);
            ImGui.SameLine();
            MsrImGuiWidgets.Badge("Cluster: PROD-HOT", MsrImGuiStyle.AccentOrange);
            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space1));
            MsrImGuiWidgets.Text(MsrTextRole.Label, "After: quiet tags, colour only where the value matters, wraps when narrow");
            float narrowW = Mathf.Min(ImGui.GetContentRegionAvail().x, 380f);
            if (ImGui.BeginChild("##GalTagNarrow", new Vector2(narrowW, MsrKit.PillHeight * 2f + 12f), false, ImGuiWindowFlags.NoScrollbar))
            {
                MsrKit.BeginTagRow();
                MsrKit.RowTag("T3", MsrImGuiStyle.GetTierVec(3));
                MsrKit.RowTag("Low · 3-8 VMs");
                MsrKit.RowTag("Financial Node");
                MsrKit.RowTag("Latency-critical", MsrTone.Danger, "Archetype: sub-5 ms host delay required");
                MsrKit.RowTag("24/7");
                MsrKit.RowTag("PROD-HOT", MsrTone.Neutral, "Cluster: click to open in MSR-VE", clickable: true);
                MsrKit.RowTag("VLAN 1", MsrTone.Neutral, "Site VLAN 1: click to open Network & SDN", clickable: true);
                MsrKit.RowText("Sino-Pacific Clearing", MsrImGuiStyle.TextMuted);
                MsrKit.EndTagRow();
            }
            ImGui.EndChild();

            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space2));
            MsrImGuiWidgets.SectionHeader("METER", "MsrKit.Meter: label/value above a thin bar");
            float half = Mathf.Floor((ImGui.GetContentRegionAvail().x - MsrImGuiStyle.Space4) * 0.5f);
            MsrKit.Meter("CPU", 0.42f, "20.6 / 48 GHz", MsrKit.ToneForFraction(0.42f), half);
            ImGui.SameLine(0f, MsrImGuiStyle.Space4);
            MsrKit.Meter("RAM (1:1)", 0.86f, "220 / 256 GB", MsrKit.ToneForFraction(0.86f), half);
            MsrKit.Meter("SAN pool", 0.97f, "29.1 / 30 TB · near full", MsrKit.ToneForFraction(0.97f), half,
                "SAN pool 97%: checkpoints and downloads stall at 100%. Add drives or move a workload.");
            ImGui.SameLine(0f, MsrImGuiStyle.Space4);
            MsrKit.Meter("Term progress", 0.64f, "9.0 / 14 d", MsrTone.Info, half);
            MsrKit.Hint("Thresholds via MsrKit.ToneForFraction (warn 80%, danger 95%). Values sit beside the bar, never on top of it.");

            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space2));
            MsrImGuiWidgets.SectionHeader("STAT TILES", "MsrKit.StatTile (clickable, selected)");
            float gap = MsrImGuiStyle.Space2;
            float tw = MsrKit.TileWidth(4, gap);
            if (MsrKit.StatTile("SLA health", "77%", "Breach below 60%", MsrTone.Warn, tw, clickable: true, selected: _demoTile == 0)) _demoTile = 0;
            ImGui.SameLine(0f, gap);
            if (MsrKit.StatTile("Revenue", "+1,581 Cr/h", "Nominal +1,533/h", MsrTone.Ok, tw, clickable: true, selected: _demoTile == 1)) _demoTile = 1;
            ImGui.SameLine(0f, gap);
            if (MsrKit.StatTile("VM fleet", "3 / 3", "Scalable 2-6 VMs", MsrTone.Info, tw, clickable: true, selected: _demoTile == 2)) _demoTile = 2;
            ImGui.SameLine(0f, gap);
            if (MsrKit.StatTile("Footprint", "22 vCPU · 48 GB · 21 TB", "Live", MsrTone.Neutral, tw, clickable: true, selected: _demoTile == 3)) _demoTile = 3;
            ImGui.Dummy(new Vector2(0f, 2f));
            tw = MsrKit.TileWidth(3, gap);
            MsrKit.StatTile("Host delay", "4 ms", null, MsrTone.Ok, tw, compact: true);
            ImGui.SameLine(0f, gap);
            MsrKit.StatTile("Clock cap", "61%", null, MsrTone.Warn, tw, compact: true);
            ImGui.SameLine(0f, gap);
            MsrKit.StatTile("Faults", "2", null, MsrTone.Danger, tw, compact: true);

            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space2));
            MsrImGuiWidgets.SectionHeader("DATA TABLE & ROW ACTIONS", "MsrKit.BeginDataTable · MsrTableColumn · CellActions");
            DrawDemoTable();

            // ---------------- Right column
            ImGui.TableSetColumnIndex(1);
            MsrImGuiWidgets.SectionHeader("ENTITY TITLE", "MsrKit.EntityTitle + caller's actions");
            float actW = MsrImGuiWidgets.MeasureButtonWidth("Live Migrate##gEa") + ImGui.GetStyle().ItemSpacing.x + MsrImGuiWidgets.MeasureButtonWidth("Break Term##gEb") + 4f;
            MsrKit.EntityTitle("HFT Order Book Router", "SLA RISK", MsrTone.Warn, actW, "Sino-Pacific Clearing · contract #A-1042");
            ImGui.SameLine();
            MsrImGuiWidgets.AlignRight(actW, minGap: 8f);
            MsrImGuiWidgets.Button("Live Migrate##gEa", MsrImGuiStyle.TonePrimary);
            ImGui.SameLine();
            MsrImGuiWidgets.Button("Break Term##gEb", MsrImGuiStyle.ToneDark);

            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space2));
            MsrImGuiWidgets.SectionHeader("PROPERTY GRID", "MsrKit.BeginProps / Prop / PropMeter");
            if (MsrKit.BeginProps("##GalProps2", pairs: 2))
            {
                MsrKit.Prop("Host", "SRV-APP-03");
                MsrKit.Prop("Rack", "RACK-A1 · U04-U05");
                MsrKit.Prop("Role", "Compute");
                MsrKit.Prop("Temp", "24 °C", MsrTone.Ok);
                MsrKit.PropMeter("CPU", 0.47f, "22.7 GHz", MsrTone.Ok);
                MsrKit.PropMeter("RAM", 0.88f, "225 GB", MsrTone.Warn);
                MsrKit.Prop("Delay", "+2 ms");
                MsrKit.Prop("Firewall", "PIN required", MsrTone.Warn, "Security perimeter NET-01 is PIN-locked.");
                MsrKit.EndProps();
            }

            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space2));
            MsrImGuiWidgets.SectionHeader("STAT ROWS", "MsrKit.StatRow for side panels");
            MsrKit.StatRow("Accrued this statement", "+1,073 Cr", MsrImGuiStyle.StatusOk);
            MsrKit.StatRow("Next statement", "20m 00s");
            MsrKit.StatRow("Locked rate vs spot", "1.12x vs 0.92x", MsrImGuiStyle.AccentCyan);

            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space2));
            MsrImGuiWidgets.SectionHeader("CALLOUTS", "MsrKit.Callout / CalloutLine / ActionLine");
            MsrKit.CalloutLine(MsrTone.Ok, "Nominal: no thermal, power, SLA, LAN or scaling alerts on this network.");
            ImGui.Dummy(new Vector2(0f, 2f));
            MsrKit.ActionLine("##gcA", MsrTone.Danger, "zpool is full: assign a VDEV or migrate ZVOLs", "+1 more", "Assign VDEV...", out _);
            ImGui.Dummy(new Vector2(0f, 2f));
            MsrKit.Callout("##gcW", MsrTone.Warn, "Term bonus paused",
                "SLA is below 80%, so the maturity bonus is on hold. Fix host delay on SRV-OVERCOMMIT to resume it.",
                "Show affected VMs##gcWa");
            ImGui.Dummy(new Vector2(0f, 2f));
            MsrKit.Callout("##gcD", MsrTone.Danger, "Split quorum on SPLIT-HA",
                "1 of 2 compute hosts is online, so 2 HA VMs are held. Bring a host back or add a third node.");

            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space2));
            MsrImGuiWidgets.SectionHeader("EMPTY STATE", "MsrKit.EmptyState");
            MsrKit.EmptyState("No active contracts", "Accepted tenders show up here with their SLA, revenue and VM fleet.",
                "Open Tender Board (16)##gEs");
            ImGui.Dummy(new Vector2(0f, MsrImGuiStyle.Space1));
            MsrKit.Hint("MsrKit.Hint: muted helper text that wraps at the panel edge and is safe with '%'.");

            ImGui.EndTable();
        }

        private static readonly string[] DemoHosts = { "SRV-APP-01", "SRV-APP-02", "SRV-BL-07" };
        private static readonly string[] DemoRacks = { "RACK-A1", "RACK-A1", "RACK-B1" };
        private static readonly string[] DemoCpu = { "20.6 / 96 GHz", "88.1 / 96 GHz", "0 / 48 GHz" };
        private static readonly float[] DemoCpuFrac = { 0.21f, 0.92f, 0f };
        private static readonly string[] DemoStatus = { "ONLINE", "THROTTLE", "OFFLINE" };
        private readonly MsrTableColumn[] _demoTableCols = new MsrTableColumn[4];
        private int _demoLocating = -1;

        private void DrawDemoTable()
        {
            float stW = MsrKit.MeasureCellStatus("THROTTLE") + 12f;
            float actW = MsrKit.MeasureRowActionsWidth("Move", "Drain", "...") + 14f;
            _demoTableCols[0] = MsrTableColumn.Status(stW);
            _demoTableCols[1] = MsrTableColumn.Stretch("Host", 1.2f);
            _demoTableCols[2] = MsrTableColumn.Stretch("CPU", 1.0f);
            _demoTableCols[3] = MsrTableColumn.Actions(actW);

            if (!MsrKit.BeginDataTable("##GalDemoTbl", _demoTableCols))
                return;

            for (int i = 0; i < DemoHosts.Length; i++)
            {
                MsrKit.DataRow(i, selected: i == 0);
                MsrKit.CellStatusCol(DemoStatus[i], i == 0 ? MsrImGuiStyle.StatusOk : i == 1 ? MsrImGuiStyle.StatusWarn : MsrImGuiStyle.StatusErr);

                ImGui.TableNextColumn();
                MsrKit.LinkText(DemoHosts[i], MsrImGuiStyle.UnitCompute, MsrNav.MeasureFilterChip(DemoHosts[i]), "Click to inspect the host", "HOST");
                ImGui.SameLine(0f, 8f);
                MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, DemoRacks[i]);

                MsrKit.CellMeterCol(DemoCpuFrac[i], DemoCpu[i], i == 1 ? MsrTone.Warn : MsrTone.Info);

                bool loc = _demoLocating == i;
                int act = MsrKit.CellActions(
                    "##galAct",
                    MsrAction.Ghost("##m", "Move", MsrTone.Info, disabled: i == 2),
                    MsrAction.Ghost("##d", "Drain", MsrTone.Warn, disabled: i == 2),
                    MsrAction.Ghost("##l", loc ? "Stop locating" : "Locate in 3D", MsrTone.Brand, active: loc),
                    MsrAction.Danger("##r", "Remove", disabled: i != 2, separatorBefore: true),
                    maxInline: 2,
                    overflowLabel: "...");
                if (act == 2) _demoLocating = loc ? -1 : i;

                MsrKit.EndDataRow();
            }
            MsrKit.EndDataTable();
            MsrKit.Hint("Declarative MsrKit.BeginDataTable + MsrKit.CellActions: top 2 actions stay inline while secondary/destructive actions fold cleanly into '...'.");
        }

        private void EnsureDemoData()
        {
            if (_demoSeries == null)
            {
                _demoSeries = new MsrRingSeries(90);
                for (int i = 0; i < 90; i++)
                    _demoSeries.Push(45f + 18f * Mathf.Sin(i * 0.21f) + 9f * Mathf.Sin(i * 0.73f));
            }

            if (_demoChecklist == null)
            {
                _demoChecklist = new List<MsrChecklistRow>
                {
                    MsrChecklistRow.Create(true, "OK", "vCPU capacity", "10", "38 free"),
                    MsrChecklistRow.Create(true, "OK", "RAM (1:1)", "24 GB", "112 GB free"),
                    MsrChecklistRow.Create(false, "BLOCKED", "Firewall module", "1", "0")
                };
            }
        }
    }
}
