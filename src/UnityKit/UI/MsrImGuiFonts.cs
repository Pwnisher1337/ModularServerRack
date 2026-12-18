using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using HarmonyLib;
using ImGuiNET;
using UnityEngine;

namespace ModularServerRack.UI
{
    internal enum MsrFontKind
    {
        Regular = 0,
        Bold = 1,
        Heading = 2,
        Metric = 3,
        Hero = 4,
        HeadingRegular = 5
    }

    /// <summary>
    /// Native-resolution ImGui font registry.
    /// <para>
    /// Stationeers uploads its ImGui font atlas with <c>FilterMode.Point</c> and a single 24 px
    /// <c>RobotoMono-Regular.ttf</c> base font (<c>ProggyFont.asset</c>), so stretching the base font
    /// produces pixelated stair-steps at 1.15x–2.0x. Instead, this registry appends four native-size
    /// rasterized <c>RobotoMono-Bold.ttf</c> fonts (Bold 1.0x, Heading ~1.15x, Metric ~1.30x,
    /// Hero ~1.65x) after Stationeers' existing fonts — leaving vanilla indices 0..N-1 untouched —
    /// so every title, KPI metric, and hero number draws crisp at 1:1 native pixels.
    /// Falls back transparently to scaled drawing if any font cannot be baked.
    /// </para>
    /// </summary>
    internal static class MsrImGuiFonts
    {
        // Permanently pinned glyph range table for ImGui's native ImFontConfig.GlyphRanges pointer.
        private static readonly ushort[] GlyphRanges =
        {
            0x0020, 0x00FF, // Basic Latin + Latin-1 Supplement (·, °, ×, ±)
            0x2010, 0x2027, // General Punctuation (–, —, ‘, ’, “, ”, •, …)
            0x2190, 0x21FF, // Arrows (←, ↑, →, ↓, ↔)
            0x2200, 0x22FF, // Mathematical Operators (≤, ≥, ≈, ≠, ∞)
            0
        };

        private static GCHandle _glyphRangesPin;
        private static bool _glyphRangesPinned;

        private static int _boldIdx = -1;
        private static int _headingIdx = -1;
        private static int _metricIdx = -1;
        private static int _heroIdx = -1;
        private static int _headingRegularIdx = -1;

        private static float _baseSizePx = 14.5f;
        private static float _boldSizePx;
        private static float _headingSizePx;
        private static float _metricSizePx;
        private static float _heroSizePx;

        private static int _expectedFontCount;
        private static int _failedAtFontCount = -1;
        private static string _loadedFontName = string.Empty;

        private static MethodInfo _tmShutdownMethod;
        private static MethodInfo _tmInitializeMethod;
        private static bool _tmMethodsResolved;

        public static bool HasNativeFonts => _boldIdx >= 0 && _headingIdx >= 0 && _metricIdx >= 0 && _heroIdx >= 0;
        public static string LoadedFontName => _loadedFontName;
        public static float BaseSizePx => _baseSizePx;
        public static float BoldSizePx => _boldSizePx;
        public static float HeadingSizePx => _headingSizePx;
        public static float MetricSizePx => _metricSizePx;
        public static float HeroSizePx => _heroSizePx;

        private static void EnsureGlyphRangesPinned()
        {
            if (_glyphRangesPinned) return;
            _glyphRangesPin = GCHandle.Alloc(GlyphRanges, GCHandleType.Pinned);
            _glyphRangesPinned = true;
        }

        /// <summary>
        /// Appends Bold (1.0x), Heading (~1.15x), Metric (~1.30x), and Hero (~1.65x) native-size fonts
        /// (plus optional HeadingRegular at ~1.15x for navigation tabs) into <paramref name="io"/>'s font atlas
        /// before <c>Build()</c> / texture upload. Used by both in-game Stationeers and the offline UiPreview tool.
        /// </summary>
        public static bool AppendNativeFonts(ImGuiIOPtr io, string boldTtfPath, float baseSizePx, string regularTtfPath = null)
        {
            if (string.IsNullOrEmpty(boldTtfPath) || !File.Exists(boldTtfPath))
                return false;

            EnsureGlyphRangesPinned();

            float basePx = baseSizePx > 6f ? baseSizePx : 14.5f;
            float boldPx = Mathf.Max(11f, Mathf.Round(basePx));
            float headingPx = Mathf.Max(boldPx + 2f, Mathf.Round(basePx * 1.15f));
            float metricPx = Mathf.Max(headingPx + 2f, Mathf.Round(basePx * MsrImGuiStyle.TypeMetric));
            float heroPx = Mathf.Max(metricPx + 3f, Mathf.Round(basePx * MsrImGuiStyle.TypeHero));

            int startCount = io.Fonts.Fonts.Size;
            io.Fonts.AddFontFromFileTTF(boldTtfPath, boldPx, ref GlyphRanges[0]);
            io.Fonts.AddFontFromFileTTF(boldTtfPath, headingPx, ref GlyphRanges[0]);
            io.Fonts.AddFontFromFileTTF(boldTtfPath, metricPx, ref GlyphRanges[0]);
            io.Fonts.AddFontFromFileTTF(boldTtfPath, heroPx, ref GlyphRanges[0]);

            if (io.Fonts.Fonts.Size < startCount + 4)
            {
                ClearIndices();
                return false;
            }

            _boldIdx = startCount;
            _headingIdx = startCount + 1;
            _metricIdx = startCount + 2;
            _heroIdx = startCount + 3;

            int headingRegIdx = -1;
            if (!string.IsNullOrEmpty(regularTtfPath) && File.Exists(regularTtfPath))
            {
                int beforeReg = io.Fonts.Fonts.Size;
                io.Fonts.AddFontFromFileTTF(regularTtfPath, headingPx, ref GlyphRanges[0]);
                if (io.Fonts.Fonts.Size > beforeReg)
                    headingRegIdx = beforeReg;
            }
            _headingRegularIdx = headingRegIdx;

            _baseSizePx = basePx;
            _boldSizePx = boldPx;
            _headingSizePx = headingPx;
            _metricSizePx = metricPx;
            _heroSizePx = heroPx;
            _expectedFontCount = io.Fonts.Fonts.Size;
            _loadedFontName = Path.GetFileName(boldTtfPath);
            return true;
        }

        /// <summary>
        /// Applies our runtime ImGui style fixups over Stationeers' <c>DefaultStyle.asset</c> baseline.
        /// Shared between live Stationeers (<see cref="EnsureBakedInGame"/>) and <c>tools/UiPreview</c>
        /// so both hosts render identical pill caps, rounded borders, and curves.
        /// </summary>
        public static void ApplyInGameStyleFixups(ImGuiStylePtr style)
        {
            // Stationeers' DefaultStyle.asset serializes legacy CircleTessellationMaxError = 1.6f, which
            // turns pill caps and rounded badges into chunky octagons. Upgrade to Dear ImGui's modern 0.30f
            // before ImGui.NewFrame() rebuilds DrawListSharedData.CircleSegmentCounts.
            if (style.CircleTessellationMaxError > 0.35f)
                style.CircleTessellationMaxError = 0.30f;
        }

        /// <summary>
        /// One-shot in-game pre-frame injector called from <see cref="MsrImGuiFontAtlasPatch"/> right before
        /// <c>TextureManager.PrepareFrame</c> and <c>ImGui.NewFrame</c>. Fast-paths in ~2 ns once baked.
        /// </summary>
        internal static void EnsureBakedInGame(ImGuiIOPtr io, object textureManager)
        {
            if (textureManager == null) return;

            ApplyInGameStyleFixups(ImGui.GetStyle());

            int currentCount = io.Fonts.Fonts.Size;
            if (HasNativeFonts && currentCount >= _expectedFontCount) return;
            if (_failedAtFontCount == currentCount) return;
            if (io.Fonts.Locked) return;

            try
            {
                string fontPath = ResolveStationeersBoldFontPath();
                if (string.IsNullOrEmpty(fontPath))
                {
                    _failedAtFontCount = currentCount;
                    ModularServerRackPlugin.Log?.LogWarning("[ModularServerRack] Native ImGui bold TTF not found in StreamingAssets/Fonts; using scaled fallback.");
                    return;
                }

                float basePx = currentCount > 0 ? io.Fonts.Fonts[0].FontSize : 14.5f;
                string regularPath = ResolveStationeersRegularFontPath();
                if (!AppendNativeFonts(io, fontPath, basePx, regularPath))
                {
                    _failedAtFontCount = currentCount;
                    return;
                }

                if (!io.Fonts.Build())
                {
                    ClearIndices();
                    _failedAtFontCount = currentCount;
                    ModularServerRackPlugin.Log?.LogWarning("[ModularServerRack] ImGui font atlas rebuild returned false; using scaled fallback.");
                    return;
                }

                ReuploadUnityAtlasTexture(io, textureManager);
                _failedAtFontCount = -1;

                ModularServerRackPlugin.Log?.LogInfo(
                    $"[ModularServerRack] Baked 4 native ImGui fonts from {_loadedFontName} " +
                    $"({_boldSizePx:F0}/{_headingSizePx:F0}/{_metricSizePx:F0}/{_heroSizePx:F0} px) into atlas (total fonts: {_expectedFontCount}).");
            }
            catch (Exception ex)
            {
                ClearIndices();
                _failedAtFontCount = currentCount;
                ModularServerRackPlugin.Log?.LogWarning($"[ModularServerRack] Failed to bake native ImGui fonts (using scaled fallback): {ex.Message}");
            }
        }

        private static string ResolveStationeersBoldFontPath()
        {
            string sa = Application.streamingAssetsPath;
            if (string.IsNullOrEmpty(sa)) return null;

            string fontsDir = Path.Combine(sa, "Fonts");
            string bold = Path.Combine(fontsDir, "RobotoMono-Bold.ttf");
            if (File.Exists(bold)) return bold;

            string regular = Path.Combine(fontsDir, "RobotoMono-Regular.ttf");
            if (File.Exists(regular)) return regular;

            return null;
        }

        private static string ResolveStationeersRegularFontPath()
        {
            string sa = Application.streamingAssetsPath;
            if (string.IsNullOrEmpty(sa)) return null;

            string regular = Path.Combine(Path.Combine(sa, "Fonts"), "RobotoMono-Regular.ttf");
            return File.Exists(regular) ? regular : null;
        }

        private static void ReuploadUnityAtlasTexture(ImGuiIOPtr io, object textureManager)
        {
            if (!_tmMethodsResolved)
            {
                Type tmType = textureManager.GetType();
                _tmShutdownMethod = AccessTools.Method(tmType, "Shutdown", Type.EmptyTypes);
                _tmInitializeMethod = AccessTools.Method(tmType, "Initialize", new[] { typeof(ImGuiIOPtr) });
                _tmMethodsResolved = true;
            }

            if (_tmShutdownMethod == null || _tmInitializeMethod == null)
                throw new MissingMethodException("TextureManager.Shutdown / Initialize(ImGuiIOPtr) not found.");

            _tmShutdownMethod.Invoke(textureManager, null);
            _tmInitializeMethod.Invoke(textureManager, new object[] { io });
        }

        private static void ClearIndices()
        {
            _boldIdx = _headingIdx = _metricIdx = _heroIdx = _headingRegularIdx = -1;
            _expectedFontCount = 0;
        }

        /// <summary>
        /// Resolves a semantic <see cref="MsrFontKind"/> to a native baked <see cref="ImFontPtr"/> and exact
        /// 1:1 draw size. Automatically falls back to the current font if not baked or if <paramref name="text"/>
        /// contains characters outside our Latin/Symbol glyph ranges (e.g. CJK user rack names).
        /// </summary>
        public static bool TryGetFont(MsrFontKind kind, string text, out ImFontPtr font, out float drawSize)
        {
            font = default;
            drawSize = 0f;
            if (kind == MsrFontKind.Regular || !HasNativeFonts) return false;
            if (!SupportsAllGlyphs(text)) return false;

            int idx;
            switch (kind)
            {
                case MsrFontKind.Bold:           idx = _boldIdx; break;
                case MsrFontKind.Heading:        idx = _headingIdx; break;
                case MsrFontKind.Metric:         idx = _metricIdx; break;
                case MsrFontKind.Hero:           idx = _heroIdx; break;
                case MsrFontKind.HeadingRegular: idx = _headingRegularIdx >= 0 ? _headingRegularIdx : _headingIdx; break;
                default: return false;
            }

            ImVector<ImFontPtr> fonts = ImGui.GetIO().Fonts.Fonts;
            if (idx < 0 || idx >= fonts.Size) return false;

            ImFontPtr candidate = fonts[idx];
            if (!candidate.IsLoaded()) return false;

            font = candidate;
            drawSize = candidate.FontSize;
            return true;
        }

        /// <summary>
        /// Resolves a requested scale multiplier (e.g. 1.12, 1.30, 1.65, 2.00) to the nearest native baked font.
        /// For standard token scales (Heading / Metric / Hero), renders at exact 1:1 native pixel size
        /// (zero bitmap stretching!). For arbitrary demo scales like 2.0x, scales from the nearest larger
        /// baked font so glyphs remain sharp.
        /// </summary>
        public static void ResolveForScale(float scale, string text, out ImFontPtr font, out float drawSize)
        {
            ImFontPtr currentFont = ImGui.GetFont();
            float baseSize = ImGui.GetFontSize();

            if (!HasNativeFonts || scale <= 1.03f || !SupportsAllGlyphs(text))
            {
                font = currentFont;
                drawSize = baseSize * scale;
                return;
            }

            MsrFontKind kind;
            if (scale < 1.23f)      kind = MsrFontKind.Heading;
            else if (scale < 1.48f) kind = MsrFontKind.Metric;
            else                    kind = MsrFontKind.Hero;

            if (!TryGetFont(kind, text, out ImFontPtr baked, out float nativePx))
            {
                font = currentFont;
                drawSize = baseSize * scale;
                return;
            }

            float targetPx = baseSize * scale;
            // Snap to exact 1:1 native pixels whenever within ~9% of the baked size so Point filtering is 100% crisp.
            font = baked;
            drawSize = Mathf.Abs(targetPx - nativePx) <= nativePx * 0.09f ? nativePx : targetPx;
        }

        public static Vector2 MeasureWithFont(ImFontPtr font, float fontSize, string text)
        {
            if (string.IsNullOrEmpty(text))
                return new Vector2(0f, Mathf.Ceil(fontSize));
            Vector2 s = font.CalcTextSizeA(fontSize, float.MaxValue, 0f, text);
            return new Vector2(Mathf.Ceil(s.x), Mathf.Ceil(s.y));
        }

        public static bool SupportsAllGlyphs(string text)
        {
            if (string.IsNullOrEmpty(text)) return true;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c <= 0x00FF) continue;
                if (c >= 0x2010 && c <= 0x2027) continue;
                if (c >= 0x2190 && c <= 0x21FF) continue;
                if (c >= 0x2200 && c <= 0x22FF) continue;
                return false;
            }
            return true;
        }
    }

    /// <summary>
    /// Pre-frame Harmony hook on <c>ImGuiNET.Unity.TextureManager.PrepareFrame(ImGuiIOPtr)</c> that injects
    /// <see cref="MsrImGuiFonts"/> once between frames (after <c>ImGui.SetCurrentContext</c> and before
    /// <c>ImGui.NewFrame</c>) with zero overhead on subsequent frames.
    /// </summary>
    [HarmonyPatch]
    internal static class MsrImGuiFontAtlasPatch
    {
        private static MethodBase _target;

        private static bool Prepare()
        {
            Type tmType = AccessTools.TypeByName("ImGuiNET.Unity.TextureManager");
            if (tmType == null) return false;
            _target = AccessTools.Method(tmType, "PrepareFrame", new[] { typeof(ImGuiIOPtr) });
            return _target != null;
        }

        private static MethodBase TargetMethod() => _target;

        [HarmonyPrefix]
        private static void Prefix(object __instance, ImGuiIOPtr io)
        {
            MsrImGuiFonts.EnsureBakedInGame(io, __instance);
        }
    }
}
