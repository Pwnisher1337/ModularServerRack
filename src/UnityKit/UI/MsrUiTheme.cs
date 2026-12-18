using System;
using TMPro;
using UnityEngine;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Shared Stationeers dark-industrial NOC color palette, procedural crisp 9-slice border sprites,
    /// and native Stationeers TextMeshPro font discovery (zero external textures or AssetBundles).
    /// </summary>
    internal static class MsrUiTheme
    {
        // Backgrounds (Stationeers dark charcoal / gunmetal slate hierarchy)
        public static readonly Color BgBackdrop   = new Color(0.03f, 0.04f, 0.06f, 0.80f);
        public static readonly Color BgWindow     = new Color(0.075f, 0.094f, 0.114f, 0.98f);
        public static readonly Color BgSidebar    = new Color(0.055f, 0.071f, 0.088f, 1.00f);
        public static readonly Color BgHeader     = new Color(0.095f, 0.118f, 0.142f, 1.00f);
        public static readonly Color BgPanel      = new Color(0.105f, 0.130f, 0.156f, 1.00f);
        public static readonly Color BgCard       = new Color(0.132f, 0.162f, 0.194f, 1.00f);
        public static readonly Color BgCardActive = new Color(0.175f, 0.220f, 0.268f, 1.00f);
        public static readonly Color BgInset      = new Color(0.060f, 0.076f, 0.092f, 1.00f);
        public static readonly Color BgMonitor    = new Color(0.048f, 0.065f, 0.082f, 1.00f);

        // Industrial Borders & Dividers
        public static readonly Color BorderSubtle = new Color(0.20f, 0.25f, 0.30f, 1.00f);
        public static readonly Color BorderStrong = new Color(0.32f, 0.40f, 0.48f, 1.00f);
        public static readonly Color BorderOrange = new Color(0.84f, 0.41f, 0.12f, 1.00f);

        // Stationeers Accents & Status Semantics
        public static readonly Color AccentOrange      = new Color(0.85f, 0.41f, 0.11f, 1.00f);
        public static readonly Color AccentOrangeHover = new Color(0.95f, 0.49f, 0.16f, 1.00f);
        public static readonly Color AccentCyan        = new Color(0.20f, 0.70f, 0.90f, 1.00f);
        public static readonly Color AccentCyanHover   = new Color(0.30f, 0.79f, 0.96f, 1.00f);
        public static readonly Color AccentCyanDark    = new Color(0.11f, 0.30f, 0.40f, 1.00f);
        public static readonly Color AccentViolet      = new Color(0.62f, 0.44f, 0.92f, 1.00f);
        public static readonly Color AccentVioletHover = new Color(0.71f, 0.54f, 0.97f, 1.00f);
        public static readonly Color AccentVioletBg    = new Color(0.20f, 0.14f, 0.32f, 1.00f);

        public static readonly Color StatusOk      = new Color(0.22f, 0.76f, 0.42f, 1.00f);
        public static readonly Color StatusOkBg    = new Color(0.09f, 0.27f, 0.16f, 1.00f);
        public static readonly Color StatusWarn    = new Color(0.92f, 0.65f, 0.18f, 1.00f);
        public static readonly Color StatusWarnBg  = new Color(0.30f, 0.21f, 0.07f, 1.00f);
        public static readonly Color StatusErr     = new Color(0.88f, 0.29f, 0.29f, 1.00f);
        public static readonly Color StatusErrBg   = new Color(0.32f, 0.10f, 0.10f, 1.00f);
        public static readonly Color StatusOff     = new Color(0.46f, 0.52f, 0.58f, 1.00f);
        public static readonly Color StatusOffBg   = new Color(0.16f, 0.19f, 0.23f, 1.00f);

        // Typography
        public static readonly Color TextPrimary   = new Color(0.91f, 0.94f, 0.96f, 1.00f);
        public static readonly Color TextSecondary = new Color(0.64f, 0.71f, 0.78f, 1.00f);
        public static readonly Color TextMuted     = new Color(0.43f, 0.50f, 0.57f, 1.00f);
        public static readonly Color TextDark      = new Color(0.06f, 0.08f, 0.10f, 1.00f);

        // Unified Hardware Tier Colors (T1 Black -> T2 Gray -> T3 Copper -> T4 Gold)
        public static readonly Color Tier1Color = new Color(0.38f, 0.43f, 0.48f, 1.00f);
        public static readonly Color Tier2Color = new Color(0.66f, 0.72f, 0.76f, 1.00f);
        public static readonly Color Tier3Color = new Color(0.82f, 0.49f, 0.26f, 1.00f);
        public static readonly Color Tier4Color = new Color(0.92f, 0.73f, 0.20f, 1.00f);

        // Server Unit Elevation Block Accents
        public static readonly Color UnitComputeAccent = new Color(0.22f, 0.68f, 0.88f, 1.00f);
        public static readonly Color UnitStorageAccent = new Color(0.88f, 0.54f, 0.16f, 1.00f);
        public static readonly Color UnitNetworkAccent = new Color(0.24f, 0.75f, 0.46f, 1.00f);
        public static readonly Color UnitBlankAccent   = new Color(0.36f, 0.41f, 0.46f, 1.00f);

        private static Sprite _solidSprite;
        private static Sprite _frameSprite;
        private static TMP_FontAsset _primaryFont;
        private static TMP_FontAsset _monoFont;
        private static bool _fontsSearched;

        public static Color GetTierColor(int tier)
        {
            switch (tier)
            {
                case 1: return Tier1Color;
                case 2: return Tier2Color;
                case 3: return Tier3Color;
                case 4: return Tier4Color;
                default: return TextMuted;
            }
        }

        public static Color GetTierBgColor(int tier)
        {
            Color c = GetTierColor(tier);
            return new Color(c.r * 0.26f, c.g * 0.26f, c.b * 0.26f, 1f);
        }

        public static Sprite SolidSprite
        {
            get
            {
                if (_solidSprite == null)
                {
                    var tex = new Texture2D(4, 4, TextureFormat.RGBA32, mipChain: false)
                    {
                        name = "MSR_UI_Solid",
                        filterMode = FilterMode.Point,
                        wrapMode = TextureWrapMode.Clamp
                    };
                    var pixels = new Color32[16];
                    for (int i = 0; i < pixels.Length; i++)
                        pixels[i] = new Color32(255, 255, 255, 255);
                    tex.SetPixels32(pixels);
                    tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
                    _solidSprite = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 100f);
                }
                return _solidSprite;
            }
        }

        /// <summary>
        /// Crisp 1px hollow outline 9-slice sprite (white border, transparent center) so we can tint
        /// panel/card borders cleanly without stretched blurry edges at any aspect ratio.
        /// </summary>
        public static Sprite FrameSprite
        {
            get
            {
                if (_frameSprite == null)
                {
                    const int s = 16;
                    var tex = new Texture2D(s, s, TextureFormat.RGBA32, mipChain: false)
                    {
                        name = "MSR_UI_Frame",
                        filterMode = FilterMode.Point,
                        wrapMode = TextureWrapMode.Clamp
                    };
                    var pixels = new Color32[s * s];
                    for (int y = 0; y < s; y++)
                    {
                        for (int x = 0; x < s; x++)
                        {
                            bool edge = (x == 0 || x == s - 1 || y == 0 || y == s - 1);
                            pixels[y * s + x] = edge
                                ? new Color32(255, 255, 255, 255)
                                : new Color32(0, 0, 0, 0);
                        }
                    }
                    tex.SetPixels32(pixels);
                    tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
                    _frameSprite = Sprite.Create(tex, new Rect(0, 0, s, s), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(2, 2, 2, 2));
                }
                return _frameSprite;
            }
        }

        public static TMP_FontAsset PrimaryFont
        {
            get
            {
                EnsureFonts();
                return _primaryFont;
            }
        }

        public static TMP_FontAsset MonoFont
        {
            get
            {
                EnsureFonts();
                return _monoFont != null ? _monoFont : _primaryFont;
            }
        }

        private static void EnsureFonts()
        {
            if (_fontsSearched && _primaryFont != null) return;
            _fontsSearched = true;

            try
            {
                TMP_FontAsset[] all = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
                TMP_FontAsset rbBook = null;
                TMP_FontAsset liberation = null;
                TMP_FontAsset mono = null;
                TMP_FontAsset anyValid = null;

                for (int i = 0; i < all.Length; i++)
                {
                    TMP_FontAsset f = all[i];
                    if (f == null || f.atlasTexture == null) continue;
                    if (anyValid == null) anyValid = f;

                    string n = f.name ?? string.Empty;
                    if (rbBook == null && n.IndexOf("RBBook", StringComparison.OrdinalIgnoreCase) >= 0)
                        rbBook = f;
                    else if (liberation == null && n.IndexOf("Liberation", StringComparison.OrdinalIgnoreCase) >= 0)
                        liberation = f;
                    else if (mono == null && (n.IndexOf("Mono", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                              n.IndexOf("Cour", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                              n.IndexOf("3270", StringComparison.OrdinalIgnoreCase) >= 0))
                        mono = f;
                }

                _primaryFont = rbBook ?? TMP_Settings.defaultFontAsset ?? liberation ?? anyValid;
                _monoFont = mono ?? _primaryFont;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ModularServerRack] TMP font lookup warning: {ex.Message}");
                _primaryFont = TMP_Settings.defaultFontAsset;
                _monoFont = _primaryFont;
            }
        }
    }
}
