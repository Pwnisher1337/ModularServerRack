using Assets.Scripts.Objects;
using ImGuiNET;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Canonical Stationeers 16-color paint palette (12 standard + 4 Metallic DLC swatches) for subtle UI
    /// paint-finish mirroring in the Hardware tab and UI-only Cluster color coding in MSR-VE.
    /// Never mutates 3D hardware colors — physical painting always stays in-world with Spray Cans.
    /// </summary>
    internal static class MsrPaintColors
    {
        public const int Count = 16;
        public const int DefaultUnpaintedIndex = 6; // Stationeers ColorWhite (default PaintableMaterial on MSR prefabs)
        public const int FirstMetallicIndex = 12;

        private struct SwatchDef
        {
            public readonly string FullName;
            public readonly string ShortName;
            public readonly Vector4 BaseColor;
            public readonly Vector4 SheenColor;
            public readonly Vector4 TextAccent;
            public readonly bool IsMetallic;

            public SwatchDef(
                string fullName,
                string shortName,
                Vector4 baseColor,
                Vector4 sheenColor,
                Vector4 textAccent,
                bool isMetallic)
            {
                FullName = fullName;
                ShortName = shortName;
                BaseColor = baseColor;
                SheenColor = sheenColor;
                TextAccent = textAccent;
                IsMetallic = isMetallic;
            }
        }

        // Exact Stationeers ColorPaletteArray slice order (0..15):
        //   0=Blue, 1=Gray, 2=Green, 3=Orange, 4=Red, 5=Yellow, 6=White, 7=Black,
        //   8=Brown, 9=Khaki, 10=Pink, 11=Purple,
        //   12=Metallic Obsidian, 13=Metallic Silver, 14=Metallic Bronze, 15=Metallic Gold
        private static readonly SwatchDef[] Swatches =
        {
            new SwatchDef("Blue",              "Blue",     Rgb( 54, 118, 184), Rgb( 88, 154, 218), Rgb( 98, 174, 240), false), // 0
            new SwatchDef("Gray",              "Gray",     Rgb(136, 140, 148), Rgb(168, 172, 180), Rgb(176, 184, 194), false), // 1
            new SwatchDef("Green",             "Green",    Rgb( 78, 158,  72), Rgb(110, 192, 104), Rgb(106, 206, 102), false), // 2
            new SwatchDef("Orange",            "Orange",   Rgb(228, 104,  38), Rgb(248, 138,  72), Rgb(246, 136,  64), false), // 3
            new SwatchDef("Red",               "Red",      Rgb(218,  52,  46), Rgb(242,  92,  86), Rgb(242,  96,  90), false), // 4
            new SwatchDef("Yellow",            "Yellow",   Rgb(230, 180,  36), Rgb(250, 208,  84), Rgb(244, 202,  76), false), // 5
            new SwatchDef("White",             "White",    Rgb(224, 226, 232), Rgb(245, 247, 250), Rgb(228, 232, 238), false), // 6
            new SwatchDef("Black",             "Black",    Rgb( 48,  52,  58), Rgb( 84,  90, 100), Rgb(154, 164, 178), false), // 7
            new SwatchDef("Brown",             "Brown",    Rgb(146,  86,  52), Rgb(182, 120,  82), Rgb(198, 136,  98), false), // 8
            new SwatchDef("Khaki",             "Khaki",    Rgb(142, 136,  94), Rgb(178, 172, 128), Rgb(188, 182, 132), false), // 9
            new SwatchDef("Pink",              "Pink",     Rgb(216,  64, 146), Rgb(244, 112, 184), Rgb(242, 118, 188), false), // 10
            new SwatchDef("Purple",            "Purple",   Rgb(142,  84, 208), Rgb(178, 124, 238), Rgb(182, 132, 240), false), // 11
            new SwatchDef("Metallic Obsidian", "Obsidian", Rgb( 82,  88, 102), Rgb(168, 180, 206), Rgb(168, 180, 204), true),  // 12
            new SwatchDef("Metallic Silver",   "Silver",   Rgb(182, 190, 204), Rgb(246, 250, 255), Rgb(218, 226, 238), true),  // 13
            new SwatchDef("Metallic Bronze",   "Bronze",   Rgb(176, 114,  62), Rgb(242, 186, 128), Rgb(224, 160, 104), true),  // 14
            new SwatchDef("Metallic Gold",     "Gold",     Rgb(214, 168,  56), Rgb(255, 232, 136), Rgb(244, 204,  98), true)   // 15
        };

        private static Vector4 Rgb(byte r, byte g, byte b) =>
            new Vector4(r / 255f, g / 255f, b / 255f, 1f);

        public static bool IsValid(int colorIndex) => colorIndex >= 0 && colorIndex < Count;

        /// <summary>
        /// True when a physical 3D Thing has been painted away from default unpainted White (index 6).
        /// </summary>
        public static bool IsCustomPainted(int colorIndex) =>
            colorIndex >= 0 && colorIndex < Count && colorIndex != DefaultUnpaintedIndex;

        public static bool IsMetallic(int colorIndex) =>
            colorIndex >= FirstMetallicIndex && colorIndex < Count;

        public static int Normalize(int colorIndex) => IsValid(colorIndex) ? colorIndex : -1;

        public static string GetDisplayName(int colorIndex) =>
            IsValid(colorIndex) ? Swatches[colorIndex].FullName : "Default";

        public static string GetShortName(int colorIndex) =>
            IsValid(colorIndex) ? Swatches[colorIndex].ShortName : "Auto";

        public static Vector4 GetBaseColor(int colorIndex) =>
            IsValid(colorIndex) ? Swatches[colorIndex].BaseColor : MsrImGuiStyle.TextMuted;

        public static Vector4 GetSheenColor(int colorIndex) =>
            IsValid(colorIndex) ? Swatches[colorIndex].SheenColor : MsrImGuiStyle.TextSecondary;

        /// <summary>
        /// Contrast-safe accent color for labels, tags, and bucket headers on dark console surfaces.
        /// </summary>
        public static Vector4 GetReadableAccent(int colorIndex) =>
            IsValid(colorIndex) ? Swatches[colorIndex].TextAccent : MsrImGuiStyle.AccentOrange;

        public static int GetThingPaintIndex(Thing thing)
        {
            if (thing == null) return -1;
            try
            {
                ColorSwatch sw = thing.CustomColor;
                if (sw == null) return -1;
                int idx = sw.Index;
                return IsValid(idx) ? idx : -1;
            }
            catch
            {
                return -1;
            }
        }

        /// <summary>
        /// Renders a crisp small paint chip (with subtle diagonal brushed sheen for Metallic swatches
        /// and a visible steel rim for dark tones like Black / Obsidian).
        /// </summary>
        public static void DrawSwatchChip(ImDrawListPtr dl, Vector2 min, Vector2 max, int colorIndex, float rounding = 2f)
        {
            if (!IsValid(colorIndex)) return;
            SwatchDef sw = Swatches[colorIndex];

            dl.AddRectFilled(min, max, MsrImGuiStyle.ToU32(sw.BaseColor), rounding);

            if (sw.IsMetallic)
            {
                // Subtle diagonal metallic reflection facet (upper-left highlight + crisp specular rim)
                Vector2 p0 = new Vector2(min.x + 1f, min.y + 1f);
                Vector2 p1 = new Vector2(max.x - 1f, min.y + 1f);
                Vector2 p2 = new Vector2(min.x + 1f, max.y - 1f);
                dl.AddTriangleFilled(p0, p1, p2, MsrImGuiStyle.WithAlpha(sw.SheenColor, 0.52f));

                // Fine specular catch-light along top-left bevel
                dl.AddLine(
                    new Vector2(min.x + 1.5f, min.y + 1.5f),
                    new Vector2(max.x - 2f, min.y + 1.5f),
                    MsrImGuiStyle.WithAlpha(sw.SheenColor, 0.88f),
                    1f);
                dl.AddRect(min, max, MsrImGuiStyle.WithAlpha(sw.SheenColor, 0.72f), rounding, 1f);
            }
            else
            {
                uint rim = colorIndex == 7 // Black needs a slightly brighter rim on dark backgrounds
                    ? MsrImGuiStyle.WithAlpha(sw.SheenColor, 0.85f)
                    : MsrImGuiStyle.WithAlpha(MsrImGuiStyle.TextPrimary, 0.24f);
                dl.AddRect(min, max, rim, rounding, 1f);
            }
        }

        /// <summary>
        /// Draws a restrained 2–2.5 px horizontal paint strip tucked along the inside top edge of a card,
        /// directly echoing the physical 3D top PaintableHull accent rail on MSR racks, servers, and blades.
        /// </summary>
        public static void DrawTopPaintRail(
            ImDrawListPtr dl,
            Vector2 boxMin,
            Vector2 boxMax,
            int colorIndex,
            float insetLeft = 8f,
            float insetRight = 8f,
            float height = 2.5f)
        {
            if (!IsValid(colorIndex)) return;
            float x0 = boxMin.x + insetLeft;
            float x1 = boxMax.x - insetRight;
            if (x1 - x0 < 10f) return;

            SwatchDef sw = Swatches[colorIndex];
            float y0 = boxMin.y + 1f;
            float y1 = y0 + height;

            if (sw.IsMetallic)
            {
                dl.AddRectFilled(new Vector2(x0, y0), new Vector2(x1, y1), MsrImGuiStyle.WithAlpha(sw.BaseColor, 0.94f), 1f);
                // Subtle central metallic sheen highlight along the strip
                float span = x1 - x0;
                float hx0 = x0 + span * 0.20f;
                float hx1 = x0 + span * 0.62f;
                dl.AddRectFilled(new Vector2(hx0, y0), new Vector2(hx1, y0 + Mathf.Max(1.2f, height * 0.55f)),
                    MsrImGuiStyle.WithAlpha(sw.SheenColor, 0.78f), 0.5f);
            }
            else if (colorIndex == 7) // Black: dark rail with a quiet hairline steel edge so it reads on dark cards
            {
                dl.AddRectFilled(new Vector2(x0, y0), new Vector2(x1, y1), MsrImGuiStyle.ToU32(sw.BaseColor), 1f);
                dl.AddLine(new Vector2(x0, y1), new Vector2(x1, y1), MsrImGuiStyle.WithAlpha(sw.SheenColor, 0.55f), 1f);
            }
            else
            {
                dl.AddRectFilled(new Vector2(x0, y0), new Vector2(x1, y1), MsrImGuiStyle.WithAlpha(sw.BaseColor, 0.84f), 1f);
            }
        }

        /// <summary>
        /// Draws a quiet inline paint swatch chip + optional short label aligned vertically to the current text line.
        /// </summary>
        public static void DrawInlinePaintBadge(int colorIndex, string hoverPrefix = "Paint")
        {
            if (!IsValid(colorIndex)) return;
            float lh = MsrImGuiWidgets.LineHeight;
            float chipSz = Mathf.Clamp(Mathf.Floor(lh * 0.50f), 8f, 12f);
            string label = GetDisplayName(colorIndex);
            float txtW = ImGui.CalcTextSize(label).x;
            float totalW = chipSz + 5f + txtW;

            Vector2 pos = ImGui.GetCursorScreenPos();
            ImGui.Dummy(new Vector2(totalW, lh));
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint($"{hoverPrefix}: {label}", MsrHintTone.Info, "PAINT");

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            float cy = pos.y + Mathf.Floor((lh - chipSz) * 0.5f);
            DrawSwatchChip(dl, new Vector2(pos.x, cy), new Vector2(pos.x + chipSz, cy + chipSz), colorIndex, 2f);
            dl.AddText(new Vector2(pos.x + chipSz + 5f, pos.y), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextMuted), label);
        }

        /// <summary>
        /// Draws a compact swatch chip alone (vertically centered in the current frame/row) with full hover hint.
        /// Used on tight single-row headers so paint color stays visible without adding a second row.
        /// </summary>
        public static void DrawInlinePaintChipOnly(int colorIndex, string hoverPrefix = "Paint")
        {
            if (!IsValid(colorIndex)) return;
            float rowH = ImGui.GetFrameHeight();
            float chipSz = Mathf.Clamp(Mathf.Floor(MsrImGuiWidgets.LineHeight * 0.50f), 9f, 12f);
            Vector2 pos = ImGui.GetCursorScreenPos();
            ImGui.Dummy(new Vector2(chipSz, rowH));
            if (ImGui.IsItemHovered())
                MsrImGuiWidgets.SetHoverHint($"{hoverPrefix}: {GetDisplayName(colorIndex)}", MsrHintTone.Info, "PAINT");

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            float cy = pos.y + Mathf.Floor((rowH - chipSz) * 0.5f);
            DrawSwatchChip(dl, new Vector2(pos.x, cy), new Vector2(pos.x + chipSz, cy + chipSz), colorIndex, 2f);
        }

        /// <summary>
        /// Renders a compact clickable swatch chip button (e.g. beside a Cluster title) to open the Cluster color picker.
        /// </summary>
        public static bool DrawClusterSwatchButton(string id, int colorIndex, bool interactive, string tooltip = null)
        {
            float btnH = ImGui.GetFrameHeight();
            float btnW = btnH;
            Vector2 pos = ImGui.GetCursorScreenPos();

            ImGui.PushID(id);
            bool clicked = false;
            if (interactive)
                clicked = ImGui.InvisibleButton("##ClstSwBtn", new Vector2(btnW, btnH));
            else
                ImGui.Dummy(new Vector2(btnW, btnH));
            bool hovered = ImGui.IsItemHovered();
            ImGui.PopID();

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            Vector4 bg = hovered && interactive ? MsrImGuiStyle.CardHoverBg : MsrImGuiStyle.FrameBg;
            Vector4 bdr = hovered && interactive ? MsrImGuiStyle.AccentOrange : MsrImGuiStyle.Border;
            dl.AddRectFilled(pos, pos + new Vector2(btnW, btnH), MsrImGuiStyle.ToU32(bg), 4f);
            dl.AddRect(pos, pos + new Vector2(btnW, btnH), MsrImGuiStyle.ToU32(bdr), 4f, 1f);

            float pad = Mathf.Clamp(Mathf.Floor(btnH * 0.24f), 4f, 7f);
            Vector2 cMin = pos + new Vector2(pad, pad);
            Vector2 cMax = pos + new Vector2(btnW - pad, btnH - pad);

            if (IsValid(colorIndex))
            {
                DrawSwatchChip(dl, cMin, cMax, colorIndex, 2f);
            }
            else
            {
                // Subtle neutral diagonal-slash empty swatch indicating Auto/Default cluster color
                dl.AddRect(cMin, cMax, MsrImGuiStyle.WithAlpha(MsrImGuiStyle.TextMuted, 0.70f), 2f, 1f);
                dl.AddLine(new Vector2(cMin.x + 2f, cMax.y - 2f), new Vector2(cMax.x - 2f, cMin.y + 2f),
                    MsrImGuiStyle.WithAlpha(MsrImGuiStyle.TextMuted, 0.65f), 1.2f);
            }

            if (hovered)
            {
                string tip = tooltip ?? (IsValid(colorIndex)
                    ? $"Cluster UI Color: {GetDisplayName(colorIndex)} (click to change · UI-only, does not paint 3D hardware)."
                    : "Cluster UI Color: Default (click to assign a UI accent color for this cluster).");
                MsrImGuiWidgets.SetHoverHint(tip, MsrHintTone.Info, "COLOR");
            }

            return clicked;
        }

        /// <summary>
        /// Compact solid-opaque ImGui popup allowing players to pick a UI-only accent color for a Cluster
        /// (Default + all 12 standard Stationeers colors + 4 metallic UI swatches).
        /// </summary>
        public static bool DrawClusterColorPickerPopup(string popupId, int currentColorIndex, out int pickedColorIndex)
        {
            pickedColorIndex = currentColorIndex;
            bool picked = false;

            ImGui.PushStyleColor(ImGuiCol.PopupBg, MsrImGuiStyle.PopupBg);
            ImGui.PushStyleColor(ImGuiCol.Border, MsrImGuiStyle.Border);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(12f, 10f));
            try
            {
                if (!ImGui.BeginPopup(popupId))
                    return false;

                try
                {
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextPrimary, "CLUSTER UI COLOR");
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "UI accent only (does not paint 3D hardware)");
                    ImGui.Spacing();

                    const float swatchSz = 26f;
                    const float gap = 6f;
                    float gridW = swatchSz * 6f + gap * 5f;

                    // Default (Auto) reset option
                    bool isDef = !IsValid(currentColorIndex);
                    if (MsrImGuiWidgets.Button(isDef ? "Default (Auto)  [Active]##ClstColDef" : "Default (Auto)##ClstColDef",
                            isDef ? MsrImGuiStyle.TonePrimary : MsrImGuiStyle.ToneDark, minWidth: gridW))
                    {
                        pickedColorIndex = -1;
                        picked = true;
                        ImGui.CloseCurrentPopup();
                    }

                    ImGui.Spacing();
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "STANDARD");
                    for (int row = 0; row < 2; row++)
                    {
                        for (int col = 0; col < 6; col++)
                        {
                            int idx = row * 6 + col;
                            if (col > 0) ImGui.SameLine(0f, gap);
                            if (DrawPickerSwatchCell(idx, currentColorIndex == idx, swatchSz))
                            {
                                pickedColorIndex = idx;
                                picked = true;
                                ImGui.CloseCurrentPopup();
                            }
                        }
                    }

                    ImGui.Spacing();
                    MsrImGuiWidgets.TextColored(MsrImGuiStyle.TextMuted, "METALLIC");
                    float metalCellW = Mathf.Floor((gridW - gap * 3f) * 0.25f);
                    for (int m = 0; m < 4; m++)
                    {
                        int idx = FirstMetallicIndex + m;
                        if (m > 0) ImGui.SameLine(0f, gap);
                        if (DrawPickerSwatchCell(idx, currentColorIndex == idx, metalCellW, swatchSz))
                        {
                            pickedColorIndex = idx;
                            picked = true;
                            ImGui.CloseCurrentPopup();
                        }
                    }
                }
                finally
                {
                    ImGui.EndPopup();
                }
            }
            finally
            {
                ImGui.PopStyleVar();
                ImGui.PopStyleColor(2);
            }

            return picked;
        }

        private static bool DrawPickerSwatchCell(int colorIndex, bool selected, float w, float h = 0f)
        {
            if (h <= 0f) h = w;
            Vector2 pos = ImGui.GetCursorScreenPos();
            ImGui.PushID(colorIndex);
            bool clicked = ImGui.InvisibleButton("##SwPick", new Vector2(w, h));
            bool hovered = ImGui.IsItemHovered();
            ImGui.PopID();

            ImDrawListPtr dl = ImGui.GetWindowDrawList();
            Vector2 pad = new Vector2(2f, 2f);
            DrawSwatchChip(dl, pos + pad, pos + new Vector2(w, h) - pad, colorIndex, 3f);

            if (selected)
                dl.AddRect(pos, pos + new Vector2(w, h), MsrImGuiStyle.ToU32(MsrImGuiStyle.AccentOrange), 4f, 2f);
            else if (hovered)
                dl.AddRect(pos, pos + new Vector2(w, h), MsrImGuiStyle.ToU32(MsrImGuiStyle.TextPrimary), 4f, 1.5f);

            if (hovered)
                MsrImGuiWidgets.SetHoverHint(GetDisplayName(colorIndex), MsrHintTone.Info, IsMetallic(colorIndex) ? "METALLIC" : "COLOR");

            return clicked;
        }
    }
}
