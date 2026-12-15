using System;
using ImGuiNET;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Semantic 3-state color bundle for rounded pill buttons.
    /// </summary>
    internal readonly struct MsrButtonTone
    {
        public readonly Vector4 Normal;
        public readonly Vector4 Hover;
        public readonly Vector4 Active;

        public MsrButtonTone(Vector4 normal, Vector4 hover, Vector4 active)
        {
            Normal = normal;
            Hover = hover;
            Active = active;
        }
    }

    /// <summary>
    /// Scoped Dear ImGui dark-charcoal NOC design tokens &amp; palette.
    /// Strictly pushes/pops every overridden color and style var (including TableRowBg,
    /// TableRowBgAlt, TableBorderStrong/Light, and CellPadding) so Stationeers' light
    /// default table colors never bleed into our console and global styles remain untouched.
    /// </summary>
    internal static class MsrImGuiStyle
    {
        // Window, Card & Surface Colors (deep high-contrast charcoal glass)
        public static readonly Vector4 WindowBg       = new Vector4(0.075f, 0.084f, 0.098f, 0.96f);
        public static readonly Vector4 ChildBg        = new Vector4(0.056f, 0.064f, 0.076f, 0.96f);
        public static readonly Vector4 CardBg         = new Vector4(0.098f, 0.112f, 0.132f, 1.00f);
        public static readonly Vector4 CardHoverBg    = new Vector4(0.132f, 0.156f, 0.188f, 1.00f);
        public static readonly Vector4 CardSelectedBg = new Vector4(0.155f, 0.228f, 0.320f, 1.00f);
        public static readonly Vector4 PopupBg        = new Vector4(0.068f, 0.078f, 0.092f, 0.98f);
        public static readonly Vector4 TitleBg        = new Vector4(0.050f, 0.058f, 0.068f, 0.99f);
        public static readonly Vector4 TitleBgActive  = new Vector4(0.064f, 0.076f, 0.092f, 0.99f);
        public static readonly Vector4 Border         = new Vector4(0.225f, 0.262f, 0.312f, 0.92f);
        public static readonly Vector4 BorderSubtle   = new Vector4(0.165f, 0.195f, 0.235f, 0.85f);
        public static readonly Vector4 Separator      = new Vector4(0.200f, 0.235f, 0.285f, 0.85f);

        // Table Colors (explicitly push BOTH TableRowBg & TableRowBgAlt so light defaults never bleed in!)
        public static readonly Vector4 TableHdrBg        = new Vector4(0.118f, 0.138f, 0.166f, 1.00f);
        public static readonly Vector4 TableRowBg        = new Vector4(0.070f, 0.080f, 0.094f, 0.98f);
        public static readonly Vector4 TableRowBgAlt     = new Vector4(0.096f, 0.110f, 0.130f, 0.98f);
        public static readonly Vector4 TableBorderStrong = new Vector4(0.240f, 0.280f, 0.335f, 0.95f);
        public static readonly Vector4 TableBorderLight  = new Vector4(0.155f, 0.184f, 0.222f, 0.80f);

        // Rounded Pill Button Tones
        public static readonly MsrButtonTone TonePrimary = new MsrButtonTone(
            new Vector4(0.215f, 0.400f, 0.620f, 1.00f),
            new Vector4(0.275f, 0.485f, 0.735f, 1.00f),
            new Vector4(0.175f, 0.340f, 0.540f, 1.00f));

        public static readonly MsrButtonTone ToneDark = new MsrButtonTone(
            new Vector4(0.145f, 0.168f, 0.198f, 1.00f),
            new Vector4(0.205f, 0.238f, 0.282f, 1.00f),
            new Vector4(0.120f, 0.140f, 0.165f, 1.00f));

        public static readonly MsrButtonTone ToneOrange = new MsrButtonTone(
            new Vector4(0.780f, 0.380f, 0.110f, 1.00f),
            new Vector4(0.890f, 0.460f, 0.155f, 1.00f),
            new Vector4(0.650f, 0.310f, 0.085f, 1.00f));

        public static readonly MsrButtonTone ToneOk = new MsrButtonTone(
            new Vector4(0.145f, 0.460f, 0.275f, 1.00f),
            new Vector4(0.190f, 0.570f, 0.345f, 1.00f),
            new Vector4(0.115f, 0.380f, 0.225f, 1.00f));

        public static readonly MsrButtonTone ToneDanger = new MsrButtonTone(
            new Vector4(0.560f, 0.180f, 0.180f, 1.00f),
            new Vector4(0.690f, 0.230f, 0.230f, 1.00f),
            new Vector4(0.460f, 0.145f, 0.145f, 1.00f));

        // Text & Accents (high contrast on charcoal backgrounds)
        public static readonly Vector4 TextPrimary   = new Vector4(0.93f, 0.95f, 0.97f, 1.00f);
        public static readonly Vector4 TextSecondary = new Vector4(0.68f, 0.74f, 0.81f, 1.00f);
        public static readonly Vector4 TextMuted     = new Vector4(0.48f, 0.54f, 0.62f, 1.00f);
        public static readonly Vector4 AccentOrange  = new Vector4(0.93f, 0.50f, 0.17f, 1.00f);
        public static readonly Vector4 AccentCyan    = new Vector4(0.30f, 0.76f, 0.96f, 1.00f);
        public static readonly Vector4 StatusOk      = new Vector4(0.26f, 0.82f, 0.48f, 1.00f);
        public static readonly Vector4 StatusWarn    = new Vector4(0.95f, 0.70f, 0.22f, 1.00f);
        public static readonly Vector4 StatusErr     = new Vector4(0.93f, 0.34f, 0.34f, 1.00f);
        public static readonly Vector4 StatusOff     = new Vector4(0.50f, 0.56f, 0.63f, 1.00f);

        // Input / Frame / Scrollbar
        public static readonly Vector4 FrameBg        = new Vector4(0.115f, 0.132f, 0.156f, 1.00f);
        public static readonly Vector4 FrameBgHover   = new Vector4(0.165f, 0.192f, 0.228f, 1.00f);
        public static readonly Vector4 Header         = new Vector4(0.165f, 0.215f, 0.280f, 0.88f);
        public static readonly Vector4 HeaderHover    = new Vector4(0.220f, 0.305f, 0.415f, 0.96f);
        public static readonly Vector4 HeaderActive   = new Vector4(0.250f, 0.365f, 0.500f, 1.00f);
        public static readonly Vector4 ScrollBg       = new Vector4(0.052f, 0.059f, 0.070f, 0.92f);
        public static readonly Vector4 ScrollGrab     = new Vector4(0.240f, 0.280f, 0.335f, 1.00f);
        public static readonly Vector4 ScrollHover    = new Vector4(0.320f, 0.380f, 0.455f, 1.00f);
        public static readonly Vector4 TextSelectedBg = new Vector4(0.240f, 0.480f, 0.780f, 0.45f);

        // Server Unit Elevation Accents
        public static readonly Vector4 UnitCompute = new Vector4(0.26f, 0.72f, 0.94f, 1.00f);
        public static readonly Vector4 UnitStorage = new Vector4(0.92f, 0.58f, 0.20f, 1.00f);
        public static readonly Vector4 UnitNetwork = new Vector4(0.28f, 0.80f, 0.50f, 1.00f);
        public static readonly Vector4 UnitBlank   = new Vector4(0.42f, 0.47f, 0.53f, 1.00f);

        // Unified T1..T4 Hardware Tier Colors
        public static readonly Vector4 Tier1 = new Vector4(0.54f, 0.60f, 0.66f, 1.00f);
        public static readonly Vector4 Tier2 = new Vector4(0.76f, 0.81f, 0.87f, 1.00f);
        public static readonly Vector4 Tier3 = new Vector4(0.88f, 0.54f, 0.30f, 1.00f);
        public static readonly Vector4 Tier4 = new Vector4(0.96f, 0.78f, 0.24f, 1.00f);

        // Consistent Layout Metrics
        public static readonly Vector2 WindowPadding = new Vector2(14f, 12f);
        public static readonly Vector2 FramePadding  = new Vector2(10f, 5f);
        public static readonly Vector2 ItemSpacing   = new Vector2(8f, 6f);
        public static readonly Vector2 CellPadding   = new Vector2(10f, 6f);

        public static Vector4 GetTierVec(int tier)
        {
            switch (tier)
            {
                case 1: return Tier1;
                case 2: return Tier2;
                case 3: return Tier3;
                case 4: return Tier4;
                default: return TextMuted;
            }
        }

        public static Vector4 GetUnitVec(MsrUnitKind kind)
        {
            switch (kind)
            {
                case MsrUnitKind.Compute2U:
                case MsrUnitKind.Compute1U:
                case MsrUnitKind.BladeChassis4U:
                case MsrUnitKind.BladeCompute: return UnitCompute;
                case MsrUnitKind.Storage2U: return UnitStorage;
                case MsrUnitKind.Network1U: return UnitNetwork;
                default: return UnitBlank;
            }
        }

        public static Vector4 GetBladeKindVec(Models.BladeModelKind kind)
        {
            switch (kind)
            {
                case Models.BladeModelKind.Heavy: return AccentOrange;
                case Models.BladeModelKind.Gpu:   return Tier3;
                default:                          return UnitCompute;
            }
        }

        public static uint ToU32(Vector4 c) => ImGui.ColorConvertFloat4ToU32(c);

        public static uint WithAlpha(Vector4 c, float alpha) =>
            ImGui.ColorConvertFloat4ToU32(new Vector4(c.x, c.y, c.z, alpha));

        public readonly struct StyleScope : IDisposable
        {
            private readonly int _colors;
            private readonly int _vars;

            public StyleScope(int colors, int vars)
            {
                _colors = colors;
                _vars = vars;
            }

            public void Dispose()
            {
                if (_vars > 0) ImGui.PopStyleVar(_vars);
                if (_colors > 0) ImGui.PopStyleColor(_colors);
            }
        }

        private static void PushCol(ref int count, ImGuiCol col, Vector4 value)
        {
            ImGui.PushStyleColor(col, value);
            count++;
        }

        private static void PushVar(ref int count, ImGuiStyleVar var, float value)
        {
            ImGui.PushStyleVar(var, value);
            count++;
        }

        private static void PushVar(ref int count, ImGuiStyleVar var, Vector2 value)
        {
            ImGui.PushStyleVar(var, value);
            count++;
        }

        public static StyleScope PushConsoleStyle()
        {
            int c = 0;
            int v = 0;

            PushCol(ref c, ImGuiCol.WindowBg, WindowBg);
            PushCol(ref c, ImGuiCol.ChildBg, ChildBg);
            PushCol(ref c, ImGuiCol.PopupBg, PopupBg);
            PushCol(ref c, ImGuiCol.TitleBg, TitleBg);
            PushCol(ref c, ImGuiCol.TitleBgActive, TitleBgActive);
            PushCol(ref c, ImGuiCol.TitleBgCollapsed, TitleBg);
            PushCol(ref c, ImGuiCol.Border, Border);
            PushCol(ref c, ImGuiCol.Separator, Separator);
            PushCol(ref c, ImGuiCol.Text, TextPrimary);
            PushCol(ref c, ImGuiCol.TextDisabled, TextMuted);
            PushCol(ref c, ImGuiCol.TextSelectedBg, TextSelectedBg);
            PushCol(ref c, ImGuiCol.FrameBg, FrameBg);
            PushCol(ref c, ImGuiCol.FrameBgHovered, FrameBgHover);
            PushCol(ref c, ImGuiCol.FrameBgActive, HeaderActive);
            PushCol(ref c, ImGuiCol.CheckMark, AccentOrange);
            PushCol(ref c, ImGuiCol.Button, TonePrimary.Normal);
            PushCol(ref c, ImGuiCol.ButtonHovered, TonePrimary.Hover);
            PushCol(ref c, ImGuiCol.ButtonActive, TonePrimary.Active);
            PushCol(ref c, ImGuiCol.Header, Header);
            PushCol(ref c, ImGuiCol.HeaderHovered, HeaderHover);
            PushCol(ref c, ImGuiCol.HeaderActive, HeaderActive);
            PushCol(ref c, ImGuiCol.TableHeaderBg, TableHdrBg);
            PushCol(ref c, ImGuiCol.TableRowBg, TableRowBg);
            PushCol(ref c, ImGuiCol.TableRowBgAlt, TableRowBgAlt);
            PushCol(ref c, ImGuiCol.TableBorderStrong, TableBorderStrong);
            PushCol(ref c, ImGuiCol.TableBorderLight, TableBorderLight);
            PushCol(ref c, ImGuiCol.ScrollbarBg, ScrollBg);
            PushCol(ref c, ImGuiCol.ScrollbarGrab, ScrollGrab);
            PushCol(ref c, ImGuiCol.ScrollbarGrabHovered, ScrollHover);
            PushCol(ref c, ImGuiCol.ScrollbarGrabActive, TonePrimary.Hover);
            PushCol(ref c, ImGuiCol.PlotHistogram, AccentCyan);
            PushCol(ref c, ImGuiCol.ResizeGrip, new Vector4(0.32f, 0.56f, 0.82f, 0.45f));
            PushCol(ref c, ImGuiCol.ResizeGripHovered, TonePrimary.Hover);
            PushCol(ref c, ImGuiCol.ResizeGripActive, AccentOrange);

            PushVar(ref v, ImGuiStyleVar.WindowRounding, 7f);
            PushVar(ref v, ImGuiStyleVar.ChildRounding, 5f);
            PushVar(ref v, ImGuiStyleVar.FrameRounding, 5f);
            PushVar(ref v, ImGuiStyleVar.PopupRounding, 6f);
            PushVar(ref v, ImGuiStyleVar.ScrollbarRounding, 5f);
            PushVar(ref v, ImGuiStyleVar.GrabRounding, 4f);
            PushVar(ref v, ImGuiStyleVar.WindowBorderSize, 1f);
            PushVar(ref v, ImGuiStyleVar.ChildBorderSize, 1f);
            PushVar(ref v, ImGuiStyleVar.PopupBorderSize, 1f);
            PushVar(ref v, ImGuiStyleVar.WindowPadding, WindowPadding);
            PushVar(ref v, ImGuiStyleVar.ItemSpacing, ItemSpacing);
            PushVar(ref v, ImGuiStyleVar.FramePadding, FramePadding);
            PushVar(ref v, ImGuiStyleVar.CellPadding, CellPadding);

            return new StyleScope(c, v);
        }
    }
}
