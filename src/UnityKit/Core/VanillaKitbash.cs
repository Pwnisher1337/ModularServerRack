using System;
using System.Collections.Generic;
using Assets.Scripts;
using Assets.Scripts.Objects;
using ProcMeshKit;
using UnityEngine;
using UnityEngine.Rendering;

namespace ModularServerRack
{
    /// <summary>
    /// Runtime Vanilla Stationeers Kitbashing layer:
    ///   - Borrows live PaintableMaterial (Texture2DArray) from StructureAreaPowerControl / GameManager
    ///   - Samples a clean flat UV patch (handling both CPU-readable and GPU-only Unity 2022 vertex buffers)
    ///   - Maps every ProcMeshKit.MaterialRole to crisp Stationeers-matched PBR & emissive materials
    ///   - Borrows native Blueprint material & GameAudioEvents from vanilla structures
    ///   - Renders crisp 512x512 3D RenderTexture thumbnails directly from procedural prefabs
    /// Zero ripped assets are ever distributed with the mod.
    /// </summary>
    public static class VanillaKitbash
    {
        private const int ThumbnailLayer = 31;
        private const int ThumbnailResolution = 256;
        private static readonly Vector3 OffWorldStudioPos = new Vector3(1150f, 1150f, 1150f);

        private static GameObject _batchStudioRoot;
        private static Camera _batchThumbCam;
        private static RenderTexture _batchThumbRt;
        private static MaterialPropertyBlock _batchThumbMpb;
        private static RenderTexture _batchPrevActiveRt;
        private static bool _thumbnailBatchActive;

        public const int PaletteTexWidth = 32;
        public const int LedAtlasWidth = 4;

        public enum PbrPaletteBucket
        {
            None = 0,
            Matte = 1,
            Satin = 2,
            Metal = 3
        }

        private static readonly Dictionary<MaterialRole, Material> RoleMaterials = new Dictionary<MaterialRole, Material>();
        private static readonly Dictionary<MaterialRole, Material> UnlitLedMaterials = new Dictionary<MaterialRole, Material>();
        private static readonly Dictionary<Material, Material> MattePaintCache = new Dictionary<Material, Material>();
        private static readonly Dictionary<Material, Material> MatteSourceCache = new Dictionary<Material, Material>();
        private static MaterialPropertyBlock _paintSyncMpb;
        private static Texture2D _paletteAlbedoTex;
        private static readonly Material[] LedStateMaterials = new Material[16];
        private static readonly Dictionary<string, (Mesh mesh, Material[] materials)> CroppedLugCache =
            new Dictionary<string, (Mesh, Material[])>();

        public static bool IsInitialized { get; private set; }
        public static bool IsHeadless => GameManager.IsBatchMode || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null;

        public static Material PaintableMaterial { get; private set; }
        public static Material BlueprintMaterial { get; private set; }
        public static Material PaletteMatteMaterial { get; private set; }
        public static Material PaletteSatinMaterial { get; private set; }
        public static Material PaletteMetalMaterial { get; private set; }
        public static bool HasLedStateAtlas => !IsHeadless && LedStateMaterials[0] != null && LedStateMaterials[15] != null;

        // Default to dead-center of Stationeers' Row 2 Col 0 paintable hull tile (u=[0.00..0.25], v=[0.50..0.75]):
        // renders crisp #E1E1E1 light NASA gray on ColorWhite and responds cleanly to all 12 Spray Can colors!
        public static Vector2 PanelUvCenter { get; private set; } = new Vector2(0.125f, 0.625f);
        public static Vector2 PanelUvHalfSpan { get; private set; } = new Vector2(0.03f, 0.03f);
        public static bool HasSampledVanillaUv { get; private set; }

        public static void Initialize(IReadOnlyList<Thing> sourcePrefabs)
        {
            if (IsInitialized && PaintableMaterial != null && RoleMaterials.Count > 0)
                return;

            RoleMaterials.Clear();
            UnlitLedMaterials.Clear();
            MattePaintCache.Clear();
            MatteSourceCache.Clear();
            CroppedLugCache.Clear();

            // 1. Live native PaintableMaterial — match vanilla StructureBatteryLarge / APC / Locker (ColorWhite!)
            //    so PaintableHull renders crisp light Stationeers gray (#E1E1E1) by default & spray-paints cleanly.
            Material swatchWhite = TryGetSwatch("White", false);
            Material swatchBlack = TryGetSwatch("Black", false);
            Material apcPaintable = FindPaintableOnPrefab(sourcePrefabs, "StructureAreaPowerControl")
                ?? FindPaintableOnPrefab(sourcePrefabs, "StructureBatteryLarge")
                ?? FindPaintableOnPrefab(sourcePrefabs, "StructureStorageLocker")
                ?? FindPaintableOnPrefab(sourcePrefabs, "StructureComputer");

            PaintableMaterial = apcPaintable ?? swatchWhite ?? GameManager.GetTextureArrayColorMaterial();

            // 2. Borrow native Stationeers Standard shader base
            Material vanillaBase =
                FindMaterialByHint(sourcePrefabs, "StructureComputer", "spaceships_dif") ??
                FindMaterialByHint(sourcePrefabs, "StructureBattery", "spaceships_dif") ??
                swatchWhite ?? apcPaintable;

            Shader nativeShader = (vanillaBase != null && vanillaBase.shader != null)
                ? vanillaBase.shader
                : Shader.Find("Standard");

            Material emissiveTemplate = TryGetSwatch("White", true) ?? TryGetSwatch("Green", true) ?? vanillaBase;

            // 3. Build crisp Stationeers PBR materials for every MaterialRole
            foreach (MaterialRole role in Enum.GetValues(typeof(MaterialRole)))
            {
                if (role == MaterialRole.PaintableHull)
                {
                    RoleMaterials[role] = PaintableMaterial;
                    continue;
                }

                MaterialAppearance app = MaterialAppearance.GetDefault(role);
                bool isEmissive = app.Emissive.R > 0.01f || app.Emissive.G > 0.01f || app.Emissive.B > 0.01f;
                Material tpl = isEmissive ? emissiveTemplate : (swatchBlack ?? vanillaBase);
                RoleMaterials[role] = CreatePbrMaterial(tpl, nativeShader, "MSR_" + app.Name, app, isEmissive);

                // Pre-build matching dark unlit matte lens material for power-driven dynamic LEDs
                if (MeshData.IsDynamicEmissive(role))
                {
                    var darkLens = new MaterialAppearance(
                        app.Name + "_Unlit",
                        new ColorRgba(app.BaseColor.R * 0.16f + 0.03f, app.BaseColor.G * 0.16f + 0.03f, app.BaseColor.B * 0.16f + 0.03f, 1f),
                        0.02f, 0.78f);
                    UnlitLedMaterials[role] = CreatePbrMaterial(swatchBlack ?? vanillaBase, nativeShader, "MSR_" + darkLens.Name, darkLens, false);
                }
            }

            // 3b. Build shared 3-bucket scalar PBR palette (PaletteMatte + PaletteSatin + PaletteMetal) collapsing
            //     15 solid opaque roles into 1-3 GPU-instanced submeshes without relying on _METALLICGLOSSMAP variants.
            BuildSharedPbrPalette(swatchBlack ?? vanillaBase, nativeShader);

            // 3c. Build 16-state single-submesh DynamicLeds atlas (Green/Cyan/Amber/Red = 4-bit mask 0..15)
            //     collapsing every 3-4 submesh LED object into 1 GPU-instanced submesh!
            BuildSharedLedAtlas(swatchBlack ?? vanillaBase, emissiveTemplate, nativeShader);

            // 4. Native Blueprint hologram material
            BlueprintMaterial = ResolveBlueprintMaterial(sourcePrefabs, nativeShader);

            // 5. Sample clean flat painted UV patch from vanilla APC / Locker / Computer
            SampleVanillaFlatUvPatch(sourcePrefabs);

            IsInitialized = true;
            Debug.Log(
                $"[ModularServerRack] VanillaKitbash initialized (headless={IsHeadless}): " +
                $"Paintable={PaintableMaterial?.name ?? "null"}, Shader={nativeShader?.name ?? "null"}, " +
                $"PaletteShader={PaletteMetalMaterial?.shader?.name ?? "none"}, LedAtlas={HasLedStateAtlas}, " +
                $"UvPatch={PanelUvCenter} +/- {PanelUvHalfSpan} (sampled={HasSampledVanillaUv})");
        }

        public static Material Resolve(MaterialRole role)
        {
            if (RoleMaterials.TryGetValue(role, out Material mat) && mat != null)
                return mat;
            return PaintableMaterial;
        }

        public static Material ResolveUnlitLed(MaterialRole role)
        {
            if (UnlitLedMaterials.TryGetValue(role, out Material mat) && mat != null)
                return mat;
            return Resolve(MaterialRole.RecessedDark);
        }

        /// <summary>
        /// Classifies <paramref name="role"/> into one of the three shared scalar-PBR palette buckets
        /// (Matte, Satin, Metal) or <see cref="PbrPaletteBucket.None"/> for Paintable/Glass/Screen/LED roles.
        /// Uses scalar _Metallic/_Glossiness instead of _METALLICGLOSSMAP because Stationeers' StandardInstanced
        /// shader strips the (_METALLICGLOSSMAP, !_EMISSION) variant and falls back to scalar chrome.
        /// </summary>
        public static PbrPaletteBucket GetPaletteBucket(MaterialRole role)
        {
            if (role == MaterialRole.PaintableHull ||
                role == MaterialRole.GlassWindow ||
                role == MaterialRole.ScreenDark ||
                MeshData.IsDynamicEmissive(role))
            {
                return PbrPaletteBucket.None;
            }

            MaterialAppearance app = MaterialAppearance.GetDefault(role);
            if (app.Transparent || app.Emissive.R > 0.01f || app.Emissive.G > 0.01f || app.Emissive.B > 0.01f)
                return PbrPaletteBucket.None;

            if (role == MaterialRole.DarkChassis || (app.Roughness >= 0.76f && app.Metallic < 0.15f))
                return PbrPaletteBucket.Matte;

            if (app.Metallic >= 0.40f)
                return PbrPaletteBucket.Metal;

            return PbrPaletteBucket.Satin;
        }

        public static float GetPaletteU(MaterialRole role) => ((int)role + 0.5f) / PaletteTexWidth;

        public static int GetLedChannelIndex(MaterialRole role)
        {
            switch (role)
            {
                case MaterialRole.LedGreen: return 0;
                case MaterialRole.LedCyan:  return 1;
                case MaterialRole.LedAmber: return 2;
                case MaterialRole.LedRed:   return 3;
                default:                    return -1;
            }
        }

        public static float GetLedChannelU(int channelIndex) => (channelIndex + 0.5f) / LedAtlasWidth;

        public static Material GetLedMaskMaterial(int mask)
        {
            return LedStateMaterials[mask & 0x0F];
        }

        private static void BuildSharedLedAtlas(Material matteTemplate, Material emissiveTemplate, Shader fallbackShader)
        {
            Array.Clear(LedStateMaterials, 0, LedStateMaterials.Length);
            if (IsHeadless) return;

            var roles = new[]
            {
                MaterialRole.LedGreen,
                MaterialRole.LedCyan,
                MaterialRole.LedAmber,
                MaterialRole.LedRed
            };
            var apps = new MaterialAppearance[LedAtlasWidth];
            for (int c = 0; c < LedAtlasWidth; c++)
                apps[c] = MaterialAppearance.GetDefault(roles[c]);

            for (int mask = 0; mask < 16; mask++)
            {
                var albedoTex = new Texture2D(LedAtlasWidth, 1, TextureFormat.RGBA32, mipChain: false, linear: false)
                {
                    name = $"MSR_LedAtlas_Albedo_{mask:X1}",
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    anisoLevel = 0,
                    hideFlags = HideFlags.HideAndDontSave
                };

                var albedoPx = new Color[LedAtlasWidth];
                for (int c = 0; c < LedAtlasWidth; c++)
                {
                    bool lit = (mask & (1 << c)) != 0;
                    MaterialAppearance a = apps[c];
                    albedoPx[c] = lit
                        ? new Color(a.BaseColor.R, a.BaseColor.G, a.BaseColor.B, 1f)
                        : new Color(a.BaseColor.R * 0.16f + 0.03f, a.BaseColor.G * 0.16f + 0.03f, a.BaseColor.B * 0.16f + 0.03f, 1f);
                }
                albedoTex.SetPixels(albedoPx);
                albedoTex.Apply(updateMipmaps: false, makeNoLongerReadable: true);

                if (mask == 0)
                {
                    Material offMat = matteTemplate != null ? new Material(matteTemplate) : new Material(fallbackShader);
                    offMat.name = "MSR_LedState_0";
                    offMat.hideFlags = HideFlags.HideAndDontSave;
                    if (offMat.HasProperty("_Color")) offMat.SetColor("_Color", Color.white);
                    if (offMat.HasProperty("_MainTex")) offMat.SetTexture("_MainTex", albedoTex);
                    if (offMat.HasProperty("_MetallicGlossMap")) offMat.SetTexture("_MetallicGlossMap", null);
                    if (offMat.HasProperty("_EmissionMap")) offMat.SetTexture("_EmissionMap", null);
                    if (offMat.HasProperty("_EmissionColor")) offMat.SetColor("_EmissionColor", Color.black);
                    if (offMat.HasProperty("_Metallic")) offMat.SetFloat("_Metallic", 0.02f);
                    if (offMat.HasProperty("_Glossiness")) offMat.SetFloat("_Glossiness", 0.06f);
                    if (offMat.HasProperty("_SpecularHighlights")) offMat.SetFloat("_SpecularHighlights", 0f);
                    if (offMat.HasProperty("_GlossyReflections")) offMat.SetFloat("_GlossyReflections", 0f);
                    offMat.DisableKeyword("_METALLICGLOSSMAP");
                    offMat.DisableKeyword("_EMISSION");
                    offMat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                    offMat.EnableKeyword("_GLOSSYREFLECTIONS_OFF");
                    offMat.enableInstancing = true;
                    LedStateMaterials[0] = offMat;
                    continue;
                }

                // sRGB texture (linear: false) matches Stationeers' Color*Emissive.mat _EmissionMap and
                // preserves exact GammaToLinear saturation: sRGB(Emissive) * sRGB(1.35) == sRGB(Emissive * 1.35)!
                var emissiveTex = new Texture2D(LedAtlasWidth, 1, TextureFormat.RGBA32, mipChain: false, linear: false)
                {
                    name = $"MSR_LedAtlas_Emissive_{mask:X1}",
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    anisoLevel = 0,
                    hideFlags = HideFlags.HideAndDontSave
                };
                var emissivePx = new Color[LedAtlasWidth];
                for (int c = 0; c < LedAtlasWidth; c++)
                {
                    bool lit = (mask & (1 << c)) != 0;
                    MaterialAppearance a = apps[c];
                    emissivePx[c] = lit
                        ? new Color(a.Emissive.R, a.Emissive.G, a.Emissive.B, 1f)
                        : Color.black;
                }
                emissiveTex.SetPixels(emissivePx);
                emissiveTex.Apply(updateMipmaps: false, makeNoLongerReadable: true);

                Material tpl = emissiveTemplate ?? matteTemplate;
                Material onMat = tpl != null ? new Material(tpl) : new Material(fallbackShader);
                onMat.name = $"MSR_LedState_{mask:X1}";
                onMat.hideFlags = HideFlags.HideAndDontSave;
                if (onMat.HasProperty("_Color")) onMat.SetColor("_Color", Color.white);
                if (onMat.HasProperty("_MainTex"))
                {
                    onMat.SetTexture("_MainTex", albedoTex);
                    onMat.SetTextureScale("_MainTex", Vector2.one);
                    onMat.SetTextureOffset("_MainTex", Vector2.zero);
                }
                if (onMat.HasProperty("_MetallicGlossMap")) onMat.SetTexture("_MetallicGlossMap", null);
                if (onMat.HasProperty("_EmissionMap"))
                {
                    onMat.SetTexture("_EmissionMap", emissiveTex);
                    onMat.SetTextureScale("_EmissionMap", Vector2.one);
                    onMat.SetTextureOffset("_EmissionMap", Vector2.zero);
                }
                if (onMat.HasProperty("_EmissionColor")) onMat.SetColor("_EmissionColor", new Color(1.35f, 1.35f, 1.35f, 1f));
                // Match vanilla ColorWhiteEmissive.mat (_Metallic=0, _Glossiness=0, only _EMISSION enabled)
                // so lit & unlit lenses have zero plastic specular sheen while staying on the exact vanilla shader variant.
                if (onMat.HasProperty("_Metallic")) onMat.SetFloat("_Metallic", 0f);
                if (onMat.HasProperty("_Glossiness")) onMat.SetFloat("_Glossiness", 0f);
                if (onMat.HasProperty("_SpecularHighlights")) onMat.SetFloat("_SpecularHighlights", 1f);
                if (onMat.HasProperty("_GlossyReflections")) onMat.SetFloat("_GlossyReflections", 1f);
                onMat.DisableKeyword("_METALLICGLOSSMAP");
                onMat.EnableKeyword("_EMISSION");
                onMat.DisableKeyword("_SPECULARHIGHLIGHTS_OFF");
                onMat.DisableKeyword("_GLOSSYREFLECTIONS_OFF");
                onMat.enableInstancing = true;
                LedStateMaterials[mask] = onMat;
            }
        }

        private static void BuildSharedPbrPalette(Material template, Shader fallbackShader)
        {
            PaletteMatteMaterial = null;
            PaletteSatinMaterial = null;
            PaletteMetalMaterial = null;
            if (IsHeadless) return;

            _paletteAlbedoTex = new Texture2D(PaletteTexWidth, 1, TextureFormat.RGBA32, mipChain: false, linear: false)
            {
                name = "MSR_PbrPalette_Albedo",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                anisoLevel = 0,
                hideFlags = HideFlags.HideAndDontSave
            };

            var albedoPx = new Color[PaletteTexWidth];
            for (int i = 0; i < PaletteTexWidth; i++)
                albedoPx[i] = new Color(0.54f, 0.57f, 0.57f, 1f);

            foreach (MaterialRole role in Enum.GetValues(typeof(MaterialRole)))
            {
                int idx = (int)role;
                if (idx < 0 || idx >= PaletteTexWidth) continue;
                MaterialAppearance app = MaterialAppearance.GetDefault(role);
                albedoPx[idx] = new Color(app.BaseColor.R, app.BaseColor.G, app.BaseColor.B, 1f);
            }

            _paletteAlbedoTex.SetPixels(albedoPx);
            _paletteAlbedoTex.Apply(updateMipmaps: false, makeNoLongerReadable: true);

            // 1. Dead-matte palette: StationHull, StationSlate, RecessedDark, RubberMat, LabelPlate
            PaletteMatteMaterial = CreatePaletteBucketMaterial(
                template, fallbackShader, "MSR_PaletteMatte", metallic: 0.00f, glossiness: 0.06f, deadMatte: true);

            // 2. Satin enamel/plastic/PCB palette: LightChassis, DarkChassis, AccentOrange, PcbGreen, AccentRed, AccentBlue
            PaletteSatinMaterial = CreatePaletteBucketMaterial(
                template, fallbackShader, "MSR_PaletteSatin", metallic: 0.12f, glossiness: 0.28f, deadMatte: false);

            // 3. Brushed & dark industrial metal palette: BrushedMetal, DarkMetal, CopperAccent, GoldContact
            PaletteMetalMaterial = CreatePaletteBucketMaterial(
                template, fallbackShader, "MSR_PaletteMetal", metallic: 0.64f, glossiness: 0.41f, deadMatte: false);
        }

        private static Material CreatePaletteBucketMaterial(
            Material template,
            Shader fallbackShader,
            string matName,
            float metallic,
            float glossiness,
            bool deadMatte)
        {
            Material mat = template != null ? new Material(template) : new Material(fallbackShader);
            mat.name = matName;
            mat.hideFlags = HideFlags.HideAndDontSave;

            if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.white);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", _paletteAlbedoTex);
            if (mat.HasProperty("_MetallicGlossMap")) mat.SetTexture("_MetallicGlossMap", null);
            if (mat.HasProperty("_EmissionMap")) mat.SetTexture("_EmissionMap", null);
            if (mat.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", Color.black);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", glossiness);
            if (mat.HasProperty("_SpecularHighlights")) mat.SetFloat("_SpecularHighlights", deadMatte ? 0f : 1f);
            if (mat.HasProperty("_GlossyReflections")) mat.SetFloat("_GlossyReflections", deadMatte ? 0f : 1f);

            mat.DisableKeyword("_METALLICGLOSSMAP");
            mat.DisableKeyword("_EMISSION");
            if (deadMatte)
            {
                mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                mat.EnableKeyword("_GLOSSYREFLECTIONS_OFF");
            }
            else
            {
                mat.DisableKeyword("_SPECULARHIGHLIGHTS_OFF");
                mat.DisableKeyword("_GLOSSYREFLECTIONS_OFF");
            }

            mat.enableInstancing = true;
            return mat;
        }

        /// <summary>
        /// Returns true when a standalone (non-Texture2DArray) Stationeers paint material is metallic
        /// (e.g. ColorYellowMetallic, ColorWhiteMetallic, ColorBrownMetallic, ColorBlackMetallic).
        /// </summary>
        public static bool IsMetallicMaterial(Material mat)
        {
            if (mat == null || mat.mainTexture is Texture2DArray) return false;
            if (!string.IsNullOrEmpty(mat.name) &&
                (mat.name.IndexOf("Metallic", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 mat.name.IndexOf("Metalic", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                return true;
            }
            if (mat.IsKeywordEnabled("_METALLICGLOSSMAP"))
                return true;
            if (mat.HasProperty("_MetallicGlossMap") && mat.GetTexture("_MetallicGlossMap") != null)
                return true;
            if (mat.HasProperty("_Metallic") && mat.GetFloat("_Metallic") > 0.25f)
                return true;
            return false;
        }

        /// <summary>
        /// Returns true when the active Stationeers ColorSwatch is a metallic spray paint
        /// (Obsidian, Silver, Bronze, Gold — marked PaintOnly in GameManager.CustomColors).
        /// </summary>
        public static bool IsMetallicPaint(ColorSwatch swatch)
        {
            if (swatch == null) return false;
            if (swatch.PaintOnly) return true;
            if (!string.IsNullOrEmpty(swatch.Name) &&
                swatch.Name.IndexOf("Metal", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }
            return swatch.Normal != null && IsMetallicMaterial(swatch.Normal);
        }

        /// <summary>
        /// Resolves the appropriate hull paint material for a given active swatch:
        ///   - Metallic spray paints: preserves Stationeers' native reflective metallic shader (TextureArrayColorSwatch / Normal)
        ///   - Standard 12 paints: returns the cached dead-matte powder-coat copy to prevent plastic glare on flat chassis panels
        /// </summary>
        public static Material GetPaintMaterial(Material source, ColorSwatch swatch)
        {
            if (source == null || IsHeadless) return source;
            if (IsMetallicPaint(swatch))
            {
                if (source.mainTexture is Texture2DArray)
                {
                    Material nativeTexArray = GameManager.GetTextureArrayColorMaterial();
                    if (nativeTexArray != null) return nativeTexArray;
                }
                if (MatteSourceCache.TryGetValue(source, out Material orig) && orig != null)
                    return orig;
                return source;
            }
            return GetMattePaintMaterial(source);
        }

        /// <summary>
        /// Returns a cached dead-matte powder-coat copy of any standard Stationeers paint material (ColorWhite, ColorBlue, etc.),
        /// eliminating harsh plastic specular glare on large flat chassis panels while keeping full Spray Can color fidelity.
        /// Standalone metallic materials are returned untouched.
        /// </summary>
        public static Material GetMattePaintMaterial(Material source)
        {
            if (source == null || IsHeadless) return source;
            if (IsMetallicMaterial(source)) return source;
            if (MattePaintCache.TryGetValue(source, out Material cached) && cached != null)
                return cached;

            // Avoid double-wrapping an already-matte copy
            if (source.name != null && source.name.StartsWith("MSR_Matte_", StringComparison.Ordinal))
                return source;

            var matte = new Material(source)
            {
                name = "MSR_Matte_" + source.name,
                hideFlags = HideFlags.HideAndDontSave
            };
            if (matte.HasProperty("_Glossiness")) matte.SetFloat("_Glossiness", 0.06f);
            if (matte.HasProperty("_Smoothness")) matte.SetFloat("_Smoothness", 0.06f);
            if (matte.HasProperty("_Metallic")) matte.SetFloat("_Metallic", 0f);
            if (matte.HasProperty("_SpecularHighlights")) matte.SetFloat("_SpecularHighlights", 0f);
            if (matte.HasProperty("_GlossyReflections")) matte.SetFloat("_GlossyReflections", 0f);
            matte.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            matte.EnableKeyword("_GLOSSYREFLECTIONS_OFF");
            matte.enableInstancing = true;

            MattePaintCache[source] = matte;
            MatteSourceCache[matte] = source;
            return matte;
        }

        /// <summary>
        /// Syncs paintable hull submeshes on a procedural MeshRenderer to match the Thing's active ColorSwatch:
        ///   - Standard non-metallic paints: dead-matte powder-coat copy (MSR_Matte_*)
        ///   - Metallic spray paints (PaintOnly / Metallic*): restores Stationeers' native TextureArrayColorSwatch
        ///     (or native metallic swatch material) so _MetallicArray, smoothness, and reflection probes render authentically.
        /// Safely ignores cloned vanilla parts (SwitchOnOff, PowerLug, DataLug), NotPaintable renderers, and TextMesh labels.
        /// </summary>
        public static void ApplyPaintFinish(MeshRenderer mr, ColorSwatch swatch)
        {
            if (mr == null || IsHeadless) return;
            if (mr.GetComponent<TextMesh>() != null) return;
            if (mr.gameObject.CompareTag("NotPaintable")) return;
            string n = mr.gameObject.name;
            if (n.StartsWith("Vanilla", StringComparison.Ordinal) || n == "SwitchOnOff" || n == "Switch" || n == "DynamicLeds" || n == "ShadowProxy")
                return;

            Material[] mats = mr.sharedMaterials;
            if (mats == null || mats.Length == 0) return;

            bool isMetallic = IsMetallicPaint(swatch);
            Material nativeTexArray = GameManager.GetTextureArrayColorMaterial();
            int colorIndex = swatch != null ? swatch.Index : -1;

            bool changed = false;
            int changedTexArrayMask = 0;

            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                if (m == null) continue;

                bool hasTrackedSource = MatteSourceCache.TryGetValue(m, out Material origSource);
                bool isMatteWrapper = hasTrackedSource ||
                    (m.name != null && m.name.StartsWith("MSR_Matte_", StringComparison.Ordinal));
                bool isTexArray = m.mainTexture is Texture2DArray;
                bool isStationeersPaint =
                    isMatteWrapper ||
                    isTexArray ||
                    m == PaintableMaterial ||
                    (m.name != null && m.name.StartsWith("Color", StringComparison.Ordinal) && m.name.IndexOf("Emissive", StringComparison.OrdinalIgnoreCase) < 0);

                if (!isStationeersPaint) continue;

                Material desired;
                if (isMetallic)
                {
                    if (isTexArray)
                        desired = nativeTexArray != null ? nativeTexArray : (origSource ?? m);
                    else if (origSource != null)
                        desired = (swatch != null && swatch.Normal != null) ? swatch.Normal : origSource;
                    else if (isMatteWrapper)
                        desired = (swatch != null && swatch.Normal != null) ? swatch.Normal : (nativeTexArray ?? PaintableMaterial ?? m);
                    else
                        desired = m;
                }
                else
                {
                    Material baseMat = origSource ?? m;
                    desired = GetMattePaintMaterial(baseMat);
                }

                if (desired != null && desired != m)
                {
                    mats[i] = desired;
                    changed = true;
                    if (desired.mainTexture is Texture2DArray && i < 31)
                        changedTexArrayMask |= (1 << i);
                }
            }

            if (changed)
            {
                mr.sharedMaterials = mats;

                // Ensure _DiffuseIndex on the per-submesh MaterialPropertyBlock stays synced after material swaps
                if (changedTexArrayMask != 0 && colorIndex >= 0)
                {
                    if (_paintSyncMpb == null)
                        _paintSyncMpb = new MaterialPropertyBlock();
                    for (int i = 0; i < mats.Length && i < 31; i++)
                    {
                        if ((changedTexArrayMask & (1 << i)) == 0) continue;
                        mr.GetPropertyBlock(_paintSyncMpb, i);
                        _paintSyncMpb.SetFloat(Thing.DiffuseIndexPropertyID, colorIndex);
                        mr.SetPropertyBlock(_paintSyncMpb, i);
                    }
                }
            }
        }

        public static void ApplyMatteHull(MeshRenderer mr)
        {
            ApplyPaintFinish(mr, null);
        }

        /// <summary>
        /// Syncs the hull paint finish (matte for standard paints, native reflective metallic for metallic spray paints)
        /// across all MeshRenderers owned directly by <paramref name="thing"/>, without clobbering slotted child Things.
        /// </summary>
        public static void ApplyMatteHullToThing(Thing thing)
        {
            if (thing == null || IsHeadless) return;
            ColorSwatch swatch = thing.CustomColor;
            MeshRenderer[] renderers = thing.GetComponentsInChildren<MeshRenderer>(includeInactive: true);
            for (int i = 0; i < renderers.Length; i++)
            {
                MeshRenderer mr = renderers[i];
                if (mr == null) continue;
                Thing owner = mr.GetComponentInParent<Thing>();
                if (owner != null && owner != thing)
                    continue;
                ApplyPaintFinish(mr, swatch);
            }
        }

        public static Thing FindPrefab(IReadOnlyList<Thing> sourcePrefabs, string prefabName)
        {
            if (sourcePrefabs == null || string.IsNullOrEmpty(prefabName)) return null;
            for (int i = 0; i < sourcePrefabs.Count; i++)
            {
                Thing t = sourcePrefabs[i];
                if (t != null && string.Equals(t.PrefabName, prefabName, StringComparison.Ordinal))
                    return t;
            }
            return null;
        }

        /// <summary>
        /// Opens a reusable off-world thumbnail studio (1 Camera, 2 Lights, 1 RenderTexture, 1 MPB)
        /// so bulk prefab registration avoids ~70 Camera/Light/RT create-and-destroy cycles.
        /// Always pair with <see cref="EndThumbnailBatch"/> in a finally block.
        /// </summary>
        public static void BeginThumbnailBatch()
        {
            if (IsHeadless || _thumbnailBatchActive) return;

            _batchPrevActiveRt = RenderTexture.active;
            _batchStudioRoot = new GameObject("MSR_ThumbStudio_Batch");
            _batchStudioRoot.transform.position = OffWorldStudioPos;
            _batchStudioRoot.layer = ThumbnailLayer;

            var camGo = new GameObject("ThumbCam");
            camGo.transform.SetParent(_batchStudioRoot.transform, worldPositionStays: false);
            _batchThumbCam = camGo.AddComponent<Camera>();
            _batchThumbCam.clearFlags = CameraClearFlags.SolidColor;
            _batchThumbCam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            _batchThumbCam.orthographic = true;
            _batchThumbCam.cullingMask = 1 << ThumbnailLayer;
            _batchThumbCam.allowHDR = false;
            _batchThumbCam.allowMSAA = true;
            _batchThumbCam.enabled = false;

            AddLight(_batchStudioRoot.transform, "Key", new Vector3(36f, 32f, 0f), new Color(1.00f, 0.99f, 0.96f), 1.35f);
            AddLight(_batchStudioRoot.transform, "Fill", new Vector3(18f, -55f, 0f), new Color(0.74f, 0.85f, 1.00f), 0.60f);

            _batchThumbRt = RenderTexture.GetTemporary(ThumbnailResolution, ThumbnailResolution, 24, RenderTextureFormat.ARGB32);
            _batchThumbRt.antiAliasing = 4;
            _batchThumbCam.targetTexture = _batchThumbRt;
            _batchThumbMpb = new MaterialPropertyBlock();
            _thumbnailBatchActive = true;
        }

        public static void EndThumbnailBatch()
        {
            if (!_thumbnailBatchActive) return;
            _thumbnailBatchActive = false;

            RenderTexture.active = _batchPrevActiveRt;
            _batchPrevActiveRt = null;
            if (_batchThumbCam != null) _batchThumbCam.targetTexture = null;
            if (_batchThumbRt != null) RenderTexture.ReleaseTemporary(_batchThumbRt);
            if (_batchStudioRoot != null) UnityEngine.Object.DestroyImmediate(_batchStudioRoot);

            _batchThumbRt = null;
            _batchThumbCam = null;
            _batchStudioRoot = null;
            _batchThumbMpb = null;
        }

        /// <summary>
        /// Renders a crisp 256x256 (4x MSAA) off-world 3D RenderTexture thumbnail directly from any procedural prefab.
        /// Reuses the active batch studio when called between <see cref="BeginThumbnailBatch"/> and <see cref="EndThumbnailBatch"/>.
        /// Safe on headless servers (returns a fallback 2D icon).
        /// </summary>
        public static Sprite RenderThumbnail(GameObject sourcePrefab, float yawDegrees = 32f, float pitchDegrees = 20f)
        {
            if (sourcePrefab == null || IsHeadless)
                return CreateFallbackSprite(new Color(0.24f, 0.28f, 0.34f, 1f));

            bool openedLocalBatch = false;
            if (!_thumbnailBatchActive)
            {
                BeginThumbnailBatch();
                openedLocalBatch = true;
            }

            GameObject host = null;
            try
            {
                host = new GameObject("Model");
                host.transform.SetParent(_batchStudioRoot.transform, worldPositionStays: false);
                host.layer = ThumbnailLayer;

                Bounds combined = default;
                bool hasBounds = false;
                MaterialPropertyBlock mpb = _batchThumbMpb ?? new MaterialPropertyBlock();

                MeshFilter[] filters = sourcePrefab.GetComponentsInChildren<MeshFilter>(includeInactive: true);
                for (int i = 0; i < filters.Length; i++)
                {
                    MeshFilter srcMf = filters[i];
                    MeshRenderer srcMr = srcMf != null ? srcMf.GetComponent<MeshRenderer>() : null;
                    if (srcMf == null || srcMr == null || srcMf.sharedMesh == null) continue;
                    if (srcMr.shadowCastingMode == ShadowCastingMode.ShadowsOnly) continue;
                    if (srcMf.gameObject.name.StartsWith("BuildState00", StringComparison.Ordinal)) continue;
                    if (!srcMf.gameObject.activeSelf && srcMf.gameObject != sourcePrefab) continue;

                    var part = new GameObject(srcMf.gameObject.name);
                    part.transform.SetParent(host.transform, worldPositionStays: false);
                    if (srcMf.transform == sourcePrefab.transform)
                    {
                        part.transform.localPosition = Vector3.zero;
                        part.transform.localRotation = Quaternion.identity;
                        part.transform.localScale = Vector3.one;
                    }
                    else
                    {
                        // Preserve exact transform even for nested children (e.g., SwitchOnOff/Switch rocker)
                        Matrix4x4 rel = sourcePrefab.transform.worldToLocalMatrix * srcMf.transform.localToWorldMatrix;
                        part.transform.localPosition = rel.MultiplyPoint3x4(Vector3.zero);
                        part.transform.localRotation = rel.rotation;
                        part.transform.localScale = rel.lossyScale;
                    }
                    part.layer = ThumbnailLayer;

                    var mf = part.AddComponent<MeshFilter>();
                    mf.sharedMesh = srcMf.sharedMesh;

                    var mr = part.AddComponent<MeshRenderer>();
                    var ledGrp = srcMf.GetComponent<MsrDynamicLedGroup>();
                    if (ledGrp != null && ledGrp.UsesSingleSubmeshAtlas && HasLedStateAtlas)
                    {
                        int litMask = ledGrp.PresentChannelMask != 0 ? ledGrp.PresentChannelMask : 0x0F;
                        mr.sharedMaterial = GetLedMaskMaterial(litMask);
                    }
                    else
                    {
                        mr.sharedMaterials = (ledGrp != null && ledGrp.LitMaterials != null && ledGrp.LitMaterials.Length > 0)
                            ? ledGrp.LitMaterials
                            : srcMr.sharedMaterials;
                    }
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;

                    // Paintable Texture2DArray slots default to clean Stationeers Gray in thumbnails
                    Material[] mats = mr.sharedMaterials;
                    if (mats != null)
                    {
                        for (int m = 0; m < mats.Length; m++)
                        {
                            if (mats[m] != null && mats[m].mainTexture is Texture2DArray)
                            {
                                mpb.Clear();
                                mpb.SetFloat(Thing.DiffuseIndexPropertyID, 1f); // Gray
                                mpb.SetVector(Thing.EMISSION_COLOR, Color.black);
                                mr.SetPropertyBlock(mpb, m);
                            }
                        }
                    }

                    if (!hasBounds)
                    {
                        combined = mr.bounds;
                        hasBounds = true;
                    }
                    else
                    {
                        combined.Encapsulate(mr.bounds);
                    }
                }

                if (!hasBounds || combined.extents.sqrMagnitude < 1e-6f)
                    return CreateFallbackSprite(new Color(0.24f, 0.28f, 0.34f, 1f));

                Vector3 target = combined.center;
                float radius = combined.extents.magnitude;
                float camDist = Mathf.Max(1.6f, radius * 4.0f);

                // Orbit from -Z (our model Front!) at 3/4 elevation
                Quaternion orbit = Quaternion.Euler(pitchDegrees, yawDegrees, 0f);
                Vector3 camDir = orbit * new Vector3(0f, 0f, -1f);

                _batchThumbCam.transform.position = target + camDir * camDist;
                _batchThumbCam.transform.LookAt(target, Vector3.up);
                _batchThumbCam.orthographicSize = radius * 0.88f;
                _batchThumbCam.nearClipPlane = 0.05f;
                _batchThumbCam.farClipPlane = camDist + radius * 4f;
                _batchThumbCam.Render();

                RenderTexture.active = _batchThumbRt;
                var tex = new Texture2D(ThumbnailResolution, ThumbnailResolution, TextureFormat.RGBA32, mipChain: false)
                {
                    name = "MSR_Thumb_" + sourcePrefab.name,
                    filterMode = FilterMode.Bilinear,
                    hideFlags = HideFlags.HideAndDontSave
                };
                tex.ReadPixels(new Rect(0, 0, ThumbnailResolution, ThumbnailResolution), 0, 0);
                tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
                return Sprite.Create(tex, new Rect(0, 0, ThumbnailResolution, ThumbnailResolution), new Vector2(0.5f, 0.5f), 100f);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ModularServerRack] Thumbnail render failed for {sourcePrefab.name}: {ex.Message}");
                return CreateFallbackSprite(new Color(0.24f, 0.28f, 0.34f, 1f));
            }
            finally
            {
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
                if (openedLocalBatch) EndThumbnailBatch();
            }
        }

        private static void AddLight(Transform parent, string name, Vector3 euler, Color color, float intensity)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, worldPositionStays: false);
            go.transform.rotation = Quaternion.Euler(euler);
            go.layer = ThumbnailLayer;

            var l = go.AddComponent<Light>();
            l.type = LightType.Directional;
            l.color = color;
            l.intensity = intensity;
            l.shadows = LightShadows.None;
            l.cullingMask = 1 << ThumbnailLayer;
        }

        private static Sprite CreateFallbackSprite(Color fill)
        {
            var tex = new Texture2D(64, 64, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            var px = new Color[64 * 64];
            for (int i = 0; i < px.Length; i++) px[i] = fill;
            tex.SetPixels(px);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, 64, 64), new Vector2(0.5f, 0.5f), 100f);
        }

        private static Material CreatePbrMaterial(Material template, Shader fallbackShader, string name, MaterialAppearance app, bool emissive)
        {
            Material mat = template != null ? new Material(template) : new Material(fallbackShader);
            mat.name = name;
            mat.hideFlags = HideFlags.HideAndDontSave;

            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", null);
            if (mat.HasProperty("_MetallicGlossMap")) mat.SetTexture("_MetallicGlossMap", null);
            if (mat.HasProperty("_EmissionMap")) mat.SetTexture("_EmissionMap", null);

            mat.DisableKeyword("_METALLICGLOSSMAP");
            if (emissive) mat.EnableKeyword("_EMISSION");
            else mat.DisableKeyword("_EMISSION");

            float smoothness = Mathf.Clamp01(1f - app.Roughness);
            bool matte = app.Roughness >= 0.76f && app.Metallic < 0.15f;
            if (matte)
            {
                mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                mat.EnableKeyword("_GLOSSYREFLECTIONS_OFF");
            }
            else
            {
                mat.DisableKeyword("_SPECULARHIGHLIGHTS_OFF");
                mat.DisableKeyword("_GLOSSYREFLECTIONS_OFF");
            }

            if (mat.HasProperty("_Color"))
                mat.SetColor("_Color", new Color(app.BaseColor.R, app.BaseColor.G, app.BaseColor.B, app.BaseColor.A));
            if (mat.HasProperty("_Metallic"))
                mat.SetFloat("_Metallic", app.Metallic);
            if (mat.HasProperty("_Glossiness"))
                mat.SetFloat("_Glossiness", matte ? 0.06f : smoothness * 0.75f); // Matches Stationeers ColorGray Gloss=0.06 / Standard <=0.5
            if (mat.HasProperty("_EmissionColor"))
            {
                mat.SetColor("_EmissionColor", emissive
                    ? new Color(app.Emissive.R * 1.35f, app.Emissive.G * 1.35f, app.Emissive.B * 1.35f, 1f)
                    : Color.black);
            }

            mat.enableInstancing = true;
            return mat;
        }

        private static Material TryGetSwatch(string colorName, bool emissive)
        {
            try
            {
                var gm = GameManager.Instance;
                if (gm == null || gm.CustomColors == null) return null;
                for (int i = 0; i < gm.CustomColors.Count; i++)
                {
                    ColorSwatch sw = gm.CustomColors[i];
                    if (sw == null || string.IsNullOrEmpty(sw.Name)) continue;
                    if (string.Equals(sw.Name, colorName, StringComparison.OrdinalIgnoreCase))
                        return emissive ? sw.Emissive : sw.Normal;
                }
            }
            catch { }
            return null;
        }

        private static Material FindPaintableOnPrefab(IReadOnlyList<Thing> sourcePrefabs, string prefabName)
        {
            Thing t = FindPrefab(sourcePrefabs, prefabName);
            return t != null ? t.PaintableMaterial : null;
        }

        private static Material FindMaterialByHint(IReadOnlyList<Thing> sourcePrefabs, string prefabName, string nameHint)
        {
            Thing t = FindPrefab(sourcePrefabs, prefabName);
            if (t == null) return null;
            MeshRenderer[] renderers = t.GetComponentsInChildren<MeshRenderer>(includeInactive: true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Material[] mats = renderers[i].sharedMaterials;
                if (mats == null) continue;
                for (int m = 0; m < mats.Length; m++)
                {
                    if (mats[m] != null && mats[m].name.IndexOf(nameHint, StringComparison.OrdinalIgnoreCase) >= 0)
                        return mats[m];
                }
            }
            return null;
        }

        private static Material ResolveBlueprintMaterial(IReadOnlyList<Thing> sourcePrefabs, Shader fallbackShader)
        {
            string[] sources = { "StructureBatteryLarge", "StructureAreaPowerControl", "StructureStorageLocker" };
            for (int i = 0; i < sources.Length; i++)
            {
                Thing t = FindPrefab(sourcePrefabs, sources[i]);
                if (t == null || t.Blueprint == null) continue;
                MeshRenderer mr = t.Blueprint.GetComponentInChildren<MeshRenderer>(includeInactive: true);
                if (mr != null && mr.sharedMaterial != null)
                    return mr.sharedMaterial;
            }
            var fallback = new Material(fallbackShader) { name = "MSR_BlueprintFallback", hideFlags = HideFlags.HideAndDontSave };
            if (fallback.HasProperty("_Color")) fallback.SetColor("_Color", new Color(0.2f, 0.7f, 1f, 0.35f));
            return fallback;
        }

        /// <summary>
        /// Samples a clean flat triangle UV patch strictly from the PAINTABLE upper half (v >= 0.52)
        /// of Stationeers' color atlas (avoiding the fixed non-paintable dark charcoal tiles in v < 0.50!).
        /// </summary>
        private static void SampleVanillaFlatUvPatch(IReadOnlyList<Thing> sourcePrefabs)
        {
            HasSampledVanillaUv = false;
            PanelUvCenter = new Vector2(0.125f, 0.625f);
            PanelUvHalfSpan = new Vector2(0.03f, 0.03f);
            if (IsHeadless || sourcePrefabs == null) return;

            string[] candidates = { "StructureAreaPowerControl", "StructureBatteryLarge", "StructureStorageLocker", "StructureComputer" };
            for (int c = 0; c < candidates.Length; c++)
            {
                Thing prefab = FindPrefab(sourcePrefabs, candidates[c]);
                if (prefab == null) continue;

                MeshFilter[] filters = prefab.GetComponentsInChildren<MeshFilter>(includeInactive: true);
                for (int f = 0; f < filters.Length; f++)
                {
                    MeshFilter mf = filters[f];
                    MeshRenderer mr = mf != null ? mf.GetComponent<MeshRenderer>() : null;
                    if (mf == null || mr == null || mf.sharedMesh == null || mr.sharedMaterials == null) continue;

                    int paintSub = -1;
                    for (int m = 0; m < mr.sharedMaterials.Length; m++)
                    {
                        Material mat = mr.sharedMaterials[m];
                        if (mat != null && (mat == prefab.PaintableMaterial || mat.mainTexture is Texture2DArray))
                        {
                            paintSub = m;
                            break;
                        }
                    }
                    if (paintSub < 0) continue;

                    if (TryReadFlatUvPatch(mf.sharedMesh, paintSub, out Vector2 center, out Vector2 halfSpan))
                    {
                        PanelUvCenter = center;
                        PanelUvHalfSpan = halfSpan;
                        HasSampledVanillaUv = true;
                        return;
                    }
                }
            }
        }

        private static bool TryReadFlatUvPatch(Mesh mesh, int submeshIndex, out Vector2 center, out Vector2 halfSpan)
        {
            center = new Vector2(0.125f, 0.625f);
            halfSpan = new Vector2(0.03f, 0.03f);

            try
            {
                Vector3[] verts;
                Vector2[] uvs;
                int[] tris;

                if (mesh.isReadable)
                {
                    verts = mesh.vertices;
                    uvs = mesh.uv;
                    tris = mesh.GetTriangles(submeshIndex);
                }
                else
                {
                    if (!TryReadGpuMesh(mesh, submeshIndex, out verts, out uvs, out tris))
                        return false;
                }

                if (verts == null || uvs == null || tris == null || uvs.Length != verts.Length)
                    return false;

                float bestAreaSq = 0f;
                Vector2 bestCenter = center;
                Vector2 bestHalf = halfSpan;

                for (int i = 0; i + 2 < tris.Length; i += 3)
                {
                    int i0 = tris[i], i1 = tris[i + 1], i2 = tris[i + 2];
                    Vector2 triCenter = (uvs[i0] + uvs[i1] + uvs[i2]) / 3f;

                    // CRITICAL: In Stationeers' color_*.png atlas, v < 0.50 holds fixed NON-paintable
                    // dark rubber/metal/PCB swatches (#2E2F2E etc.)! Strictly sample Row 2 paintable hull (v in [0.54, 0.71])
                    // and keep all 3 vertices well inside the same 256x256 tile so mipmaps never bleed.
                    if (triCenter.y < 0.54f || triCenter.y > 0.71f || triCenter.x < 0.04f || triCenter.x > 0.46f)
                        continue;

                    Vector2 du1 = uvs[i1] - uvs[i0];
                    Vector2 du2 = uvs[i2] - uvs[i0];
                    if (Mathf.Abs(du1.x * du2.y - du1.y * du2.x) < 1e-6f) continue;

                    float areaSq = Vector3.Cross(verts[i1] - verts[i0], verts[i2] - verts[i0]).sqrMagnitude;
                    if (areaSq > bestAreaSq)
                    {
                        bestAreaSq = areaSq;
                        // Snap to the clean center of whichever 0.25x0.25 paintable tile this triangle belongs to
                        float tileU = Mathf.Floor(triCenter.x * 4f) * 0.25f + 0.125f;
                        float tileV = Mathf.Floor(triCenter.y * 4f) * 0.25f + 0.125f;
                        bestCenter = new Vector2(tileU, tileV);
                        bestHalf = new Vector2(0.03f, 0.03f);
                    }
                }

                if (bestAreaSq > 0f)
                {
                    center = bestCenter;
                    halfSpan = bestHalf;
                    return true;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ModularServerRack] UV patch read skipped on {mesh.name}: {ex.Message}");
            }
            return false;
        }

        private static bool TryReadGpuMesh(Mesh mesh, int submeshIndex, out Vector3[] verts, out Vector2[] uvs, out int[] tris)
        {
            verts = null;
            uvs = null;
            tris = null;
            if (mesh == null || submeshIndex < 0 || submeshIndex >= mesh.subMeshCount) return false;
            if (!mesh.HasVertexAttribute(VertexAttribute.Position) || !mesh.HasVertexAttribute(VertexAttribute.TexCoord0)) return false;

            int vCount = mesh.vertexCount;
            var vArr = new Vector3[vCount];
            var uvArr = new Vector2[vCount];

            ReadAttr(mesh, VertexAttribute.Position, (i, x, y, z) => vArr[i] = new Vector3(x, y, z));
            ReadAttr(mesh, VertexAttribute.TexCoord0, (i, x, y, _) => uvArr[i] = new Vector2(x, y));
            verts = vArr;
            uvs = uvArr;

            SubMeshDescriptor desc = mesh.GetSubMesh(submeshIndex);
            using (GraphicsBuffer ib = mesh.GetIndexBuffer())
            {
                byte[] raw = ReadGraphicsBufferBytes(ib);

                bool u32 = mesh.indexFormat == IndexFormat.UInt32;
                int stride = u32 ? 4 : 2;
                tris = new int[desc.indexCount];
                for (int i = 0; i < desc.indexCount; i++)
                {
                    int off = (desc.indexStart + i) * stride;
                    tris[i] = u32 ? (int)BitConverter.ToUInt32(raw, off) : BitConverter.ToUInt16(raw, off);
                }
            }
            return true;
        }

        private static byte[] ReadGraphicsBufferBytes(GraphicsBuffer buf)
        {
            int totalBytes = buf.count * buf.stride;
            if (totalBytes <= 0) return Array.Empty<byte>();
            var raw = new byte[totalBytes];
            if (totalBytes % 4 == 0)
            {
                var words = new uint[totalBytes / 4];
                buf.GetData(words);
                Buffer.BlockCopy(words, 0, raw, 0, totalBytes);
            }
            else if (totalBytes % 2 == 0)
            {
                var halfs = new ushort[totalBytes / 2];
                buf.GetData(halfs);
                Buffer.BlockCopy(halfs, 0, raw, 0, totalBytes);
            }
            else
            {
                buf.GetData(raw);
            }
            return raw;
        }

        private static void ReadAttr(Mesh mesh, VertexAttribute attr, Action<int, float, float, float> setter)
        {
            VertexAttributeFormat fmt = mesh.GetVertexAttributeFormat(attr);
            int bytesPerComp = fmt == VertexAttributeFormat.Float32 ? 4 : 2;
            int stream = mesh.GetVertexAttributeStream(attr);
            int stride = mesh.GetVertexBufferStride(stream);
            int offset = mesh.GetVertexAttributeOffset(attr);
            int dim = mesh.GetVertexAttributeDimension(attr);

            using (GraphicsBuffer vb = mesh.GetVertexBuffer(stream))
            {
                byte[] raw = ReadGraphicsBufferBytes(vb);

                int count = mesh.vertexCount;
                for (int i = 0; i < count; i++)
                {
                    int o = i * stride + offset;
                    float x = ReadScalar(raw, o, bytesPerComp);
                    float y = dim >= 2 ? ReadScalar(raw, o + bytesPerComp, bytesPerComp) : 0f;
                    float z = dim >= 3 ? ReadScalar(raw, o + bytesPerComp * 2, bytesPerComp) : 0f;
                    setter(i, x, y, z);
                }
            }
        }

        private static float ReadScalar(byte[] raw, int offset, int bytesPerComp)
        {
            if (bytesPerComp == 4) return BitConverter.ToSingle(raw, offset);
            return Mathf.HalfToFloat(BitConverter.ToUInt16(raw, offset));
        }

        // =====================================================================
        // RUNTIME VANILLA PART CLONING & LUG MESH EXTRACTION
        // =====================================================================

        /// <summary>
        /// Clones Stationeers' native animated glowing SwitchOnOff assembly (bezel + pivoting rocker +
        /// native Red / Green / GreenEmissive / Error materials + native click sound) from a vanilla device.
        /// </summary>
        public static bool TryCloneVanillaPowerSwitch(
            IReadOnlyList<Thing> sourcePrefabs,
            Thing host,
            Vector3 localPosition,
            Quaternion localRotation,
            Vector3 localScale,
            out Objects.SwitchOnOff clonedSwitch,
            out BoxCollider triggerCollider)
        {
            clonedSwitch = null;
            triggerCollider = null;
            if (sourcePrefabs == null || host == null) return false;

            string[] sources = { "StructureBatteryLarge", "StructureTransformerSmall", "StructureArcFurnace" };
            Objects.SwitchOnOff template = null;
            for (int i = 0; i < sources.Length; i++)
            {
                Thing prefab = FindPrefab(sourcePrefabs, sources[i]);
                if (prefab == null) continue;
                template = prefab.GetComponentInChildren<Objects.SwitchOnOff>(includeInactive: true);
                if (template != null) break;
            }

            if (template == null)
            {
                Debug.LogWarning("[ModularServerRack] Could not locate vanilla Objects.SwitchOnOff template.");
                return false;
            }

            GameObject cloneGo = UnityEngine.Object.Instantiate(template.gameObject, host.transform, worldPositionStays: false);
            cloneGo.name = "SwitchOnOff";
            cloneGo.SetActive(true);
            cloneGo.transform.localPosition = localPosition;
            cloneGo.transform.localRotation = localRotation;
            cloneGo.transform.localScale = localScale;
            SetLayerRecursive(cloneGo, host.gameObject.layer);

            clonedSwitch = cloneGo.GetComponent<Objects.SwitchOnOff>();
            if (clonedSwitch == null)
            {
                UnityEngine.Object.DestroyImmediate(cloneGo);
                return false;
            }

            clonedSwitch.SetParentThing(host);

            // Enable the vanilla SwitchBaseNoShadow bezel frame in clean dark industrial gunmetal
            // (child "Switch" rocker keeps its exact native Red / Green / EmissiveGreen / Error materials!)
            // Keep shadow casting Off on tiny recessed switches so they never add per-light shadow draw calls.
            MeshRenderer[] switchMrs = cloneGo.GetComponentsInChildren<MeshRenderer>(includeInactive: true);
            for (int i = 0; i < switchMrs.Length; i++)
            {
                if (switchMrs[i] == null) continue;
                switchMrs[i].shadowCastingMode = ShadowCastingMode.Off;
                switchMrs[i].receiveShadows = true;
            }
            var bezelMr = cloneGo.GetComponent<MeshRenderer>();
            if (bezelMr != null)
            {
                bezelMr.enabled = true;
                bezelMr.shadowCastingMode = ShadowCastingMode.Off;
                bezelMr.receiveShadows = true;
                bezelMr.sharedMaterial = Resolve(MaterialRole.DarkMetal);
            }

            triggerCollider = clonedSwitch.InteractOnOffCollider as BoxCollider
                ?? cloneGo.GetComponent<BoxCollider>();
            if (triggerCollider != null)
            {
                triggerCollider.enabled = true;
                triggerCollider.isTrigger = true;
            }

            return true;
        }

        /// <summary>
        /// Extracts a clean, watertight vanilla Station Battery Power Input port live from StructureBatteryLarge
        /// (94 tris, 0 straddlers: heavy charcoal shroud + orange terminal + 3D raised yellow lightning bolt + twin pins),
        /// reoriented so local (0,0,0) sits on the SmallGrid cell boundary facing +Z outward with +Y up.
        /// Falls back to StructureAreaPowerControl if StructureBatteryLarge is unavailable. Safe on headless servers.
        /// </summary>
        public static GameObject TryAttachVanillaPowerConnector(
            IReadOnlyList<Thing> sourcePrefabs,
            Transform parent,
            int layer,
            Vector3 localPosition,
            Quaternion localRotation)
        {
            if (IsHeadless || sourcePrefabs == null || parent == null) return null;

            // 1. Primary: Station Battery (StructureBatteryLarge) rear Power Input port at (0.5, 0, +0.75) facing +Z
            //    Exact island bounds: X=[0.4510..0.5490], Y=[-0.0516..+0.1248], Z=[0.6530..0.7568] (0 boundary straddlers)
            Bounds batRegion = new Bounds();
            batRegion.SetMinMax(new Vector3(0.44f, -0.06f, 0.64f), new Vector3(0.56f, 0.135f, 0.77f));
            Matrix4x4 batReorient = Matrix4x4.Translate(new Vector3(-0.5f, 0f, -0.75f));

            if (TryExtractCroppedVanillaMesh(
                    sourcePrefabs, "StructureBatteryLarge", batRegion, batReorient,
                    "MSR_BatteryPowerPort", out Mesh lugMesh, out Material[] lugMats))
            {
                return SpawnLugObject("VanillaBatteryPowerPort", parent, layer, localPosition, localRotation, lugMesh, lugMats);
            }

            // 2. Fallback: APC +X power lug
            Bounds apcRegion = new Bounds();
            apcRegion.SetMinMax(new Vector3(0.119f, -0.045f, -0.040f), new Vector3(0.265f, 0.045f, 0.060f));
            var apcReorient = new Matrix4x4(
                new Vector4(0f, 0f, 1f, 0f),
                new Vector4(1f, 0f, 0f, 0f),
                new Vector4(0f, 1f, 0f, 0f),
                new Vector4(0f, 0f, -0.250f, 1f));

            if (!TryExtractCroppedVanillaMesh(
                    sourcePrefabs, "StructureAreaPowerControl", apcRegion, apcReorient,
                    "MSR_VanillaPowerLug", out lugMesh, out lugMats))
            {
                return null;
            }

            return SpawnLugObject("VanillaPowerConnectorLug", parent, layer, localPosition, localRotation, lugMesh, lugMats);
        }

        /// <summary>
        /// Extracts a clean, watertight vanilla Station Battery Logic/Data port live from StructureBatteryLarge
        /// (150 tris, 0 straddlers: heavy charcoal shroud + emerald-green data collar + 3D raised data icon + twin pins),
        /// rotated 180 deg around +Y so local (0,0,0) sits on the SmallGrid cell boundary facing +Z outward with +Y up.
        /// Falls back to StructureCableAnalysizer if StructureBatteryLarge is unavailable. Safe on headless servers.
        /// </summary>
        public static GameObject TryAttachVanillaDataConnector(
            IReadOnlyList<Thing> sourcePrefabs,
            Transform parent,
            int layer,
            Vector3 localPosition,
            Quaternion localRotation)
        {
            if (IsHeadless || sourcePrefabs == null || parent == null) return null;

            // 1. Primary: Station Battery (StructureBatteryLarge) front-left Data port at (0.0, 0, -0.25) facing -Z
            //    Exact island bounds: X=[-0.0490..+0.0490], Y=[-0.0516..+0.1248], Z=[-0.2554..-0.1530] (0 boundary straddlers)
            //    Shift +0.25 on Z then rotate 180° around Y (det = +1) -> faces +Z outward, upright and un-mirrored!
            Bounds batRegion = new Bounds();
            batRegion.SetMinMax(new Vector3(-0.06f, -0.06f, -0.27f), new Vector3(0.06f, 0.135f, -0.14f));
            Matrix4x4 batReorient = Matrix4x4.Rotate(Quaternion.Euler(0f, 180f, 0f)) * Matrix4x4.Translate(new Vector3(0f, 0f, 0.25f));

            if (TryExtractCroppedVanillaMesh(
                    sourcePrefabs, "StructureBatteryLarge", batRegion, batReorient,
                    "MSR_BatteryDataPort", out Mesh lugMesh, out Material[] lugMats))
            {
                return SpawnLugObject("VanillaBatteryDataPort", parent, layer, localPosition, localRotation, lugMesh, lugMats);
            }

            // 2. Fallback: CableAnalyser -X data lug
            Bounds caRegion = new Bounds();
            caRegion.SetMinMax(new Vector3(-0.260f, -0.055f, -0.075f), new Vector3(-0.120f, 0.055f, 0.075f));
            var caReorient = new Matrix4x4(
                new Vector4(0f, 0f, -1f, 0f),
                new Vector4(0f, 1f, 0f, 0f),
                new Vector4(1f, 0f, 0f, 0f),
                new Vector4(0f, 0f, -0.250f, 1f));

            if (!TryExtractCroppedVanillaMesh(
                    sourcePrefabs, "StructureCableAnalysizer", caRegion, caReorient,
                    "MSR_VanillaDataLug", out lugMesh, out lugMats))
            {
                return null;
            }

            return SpawnLugObject("VanillaDataConnectorLug", parent, layer, localPosition, localRotation, lugMesh, lugMats);
        }

        private static GameObject SpawnLugObject(
            string name,
            Transform parent,
            int layer,
            Vector3 localPosition,
            Quaternion localRotation,
            Mesh mesh,
            Material[] materials)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, worldPositionStays: false);
            go.transform.localPosition = localPosition;
            go.transform.localRotation = localRotation;
            go.transform.localScale = Vector3.one;
            go.layer = layer;

            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;

            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterials = materials;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = true;
            mr.lightProbeUsage = LightProbeUsage.BlendProbes;
            mr.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
            return go;
        }

        private static bool TryExtractCroppedVanillaMesh(
            IReadOnlyList<Thing> sourcePrefabs,
            string prefabName,
            Bounds prefabLocalRegion,
            Matrix4x4 reorientToLugLocal,
            string cacheKey,
            out Mesh outMesh,
            out Material[] outMaterials)
        {
            if (CroppedLugCache.TryGetValue(cacheKey, out var cached) && cached.mesh != null)
            {
                outMesh = cached.mesh;
                outMaterials = cached.materials;
                return true;
            }

            outMesh = null;
            outMaterials = null;
            if (IsHeadless) return false;

            try
            {
                Thing prefab = FindPrefab(sourcePrefabs, prefabName);
                if (prefab == null)
                {
                    Debug.LogWarning($"[ModularServerRack] Vanilla lug source '{prefabName}' not found.");
                    return false;
                }

                MeshFilter srcMf = prefab.GetComponent<MeshFilter>();
                MeshRenderer srcMr = prefab.GetComponent<MeshRenderer>();
                if (srcMf == null || srcMr == null || srcMf.sharedMesh == null)
                {
                    MeshFilter[] all = prefab.GetComponentsInChildren<MeshFilter>(includeInactive: true);
                    for (int i = 0; i < all.Length; i++)
                    {
                        if (all[i] != null && all[i].sharedMesh != null && string.Equals(all[i].name, prefabName, StringComparison.Ordinal))
                        {
                            srcMf = all[i];
                            srcMr = all[i].GetComponent<MeshRenderer>();
                            break;
                        }
                    }
                }

                if (srcMf == null || srcMr == null || srcMf.sharedMesh == null)
                {
                    Debug.LogWarning($"[ModularServerRack] Vanilla lug source '{prefabName}' has no root MeshFilter/MeshRenderer.");
                    return false;
                }

                Mesh srcMesh = srcMf.sharedMesh;
                if (!TryReadFullMesh(srcMesh, out Vector3[] srcVerts, out Vector3[] srcNormals, out Vector2[] srcUvs, out int[][] srcSubTris))
                {
                    Debug.LogWarning($"[ModularServerRack] Failed reading geometry from '{prefabName}'.");
                    return false;
                }

                Matrix4x4 toPrefabLocal = prefab.transform.worldToLocalMatrix * srcMf.transform.localToWorldMatrix;
                Matrix4x4 toLugLocal = reorientToLugLocal * toPrefabLocal;
                bool flipWinding = toLugLocal.determinant < 0f;
                bool hasNormals = srcNormals != null && srcNormals.Length == srcVerts.Length;

                // Pre-transform positions into prefab-local space for clean region filtering
                var prefabPos = new Vector3[srcVerts.Length];
                for (int i = 0; i < srcVerts.Length; i++)
                    prefabPos[i] = toPrefabLocal.MultiplyPoint3x4(srcVerts[i]);

                var newVerts = new List<Vector3>(256);
                var newNormals = new List<Vector3>(256);
                var newUvs = new List<Vector2>(256);
                var remap = new Dictionary<int, int>(256);
                var keptSubTris = new List<int[]>();
                var keptMaterials = new List<Material>();
                Material[] srcMats = srcMr.sharedMaterials ?? Array.Empty<Material>();

                for (int s = 0; s < srcSubTris.Length; s++)
                {
                    int[] tris = srcSubTris[s];
                    if (tris == null || tris.Length < 3) continue;

                    var subOut = new List<int>(tris.Length / 4);
                    for (int t = 0; t + 2 < tris.Length; t += 3)
                    {
                        int i0 = tris[t];
                        int i1 = tris[t + 1];
                        int i2 = tris[t + 2];
                        if (!prefabLocalRegion.Contains(prefabPos[i0]) ||
                            !prefabLocalRegion.Contains(prefabPos[i1]) ||
                            !prefabLocalRegion.Contains(prefabPos[i2]))
                        {
                            continue;
                        }

                        int v0 = MapVertex(i0, srcVerts, srcNormals, srcUvs, hasNormals, toLugLocal, remap, newVerts, newNormals, newUvs);
                        int v1 = MapVertex(i1, srcVerts, srcNormals, srcUvs, hasNormals, toLugLocal, remap, newVerts, newNormals, newUvs);
                        int v2 = MapVertex(i2, srcVerts, srcNormals, srcUvs, hasNormals, toLugLocal, remap, newVerts, newNormals, newUvs);

                        subOut.Add(v0);
                        subOut.Add(flipWinding ? v2 : v1);
                        subOut.Add(flipWinding ? v1 : v2);
                    }

                    if (subOut.Count > 0)
                    {
                        keptSubTris.Add(subOut.ToArray());
                        keptMaterials.Add(s < srcMats.Length ? srcMats[s] : PaintableMaterial);
                    }
                }

                if (newVerts.Count < 12 || keptSubTris.Count == 0)
                {
                    Debug.LogWarning($"[ModularServerRack] Cropped lug '{cacheKey}' from '{prefabName}' yielded too few vertices ({newVerts.Count}).");
                    return false;
                }

                var mesh = new Mesh
                {
                    name = cacheKey,
                    indexFormat = newVerts.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16,
                    hideFlags = HideFlags.HideAndDontSave
                };
                mesh.SetVertices(newVerts);
                mesh.SetUVs(0, newUvs);
                if (hasNormals)
                    mesh.SetNormals(newNormals);

                mesh.subMeshCount = keptSubTris.Count;
                for (int s = 0; s < keptSubTris.Count; s++)
                    mesh.SetTriangles(keptSubTris[s], s, calculateBounds: false);

                if (!hasNormals)
                    mesh.RecalculateNormals();
                mesh.RecalculateTangents();
                mesh.RecalculateBounds();

                outMesh = mesh;
                outMaterials = keptMaterials.ToArray();
                CroppedLugCache[cacheKey] = (outMesh, outMaterials);
                Debug.Log($"[ModularServerRack] Extracted vanilla connector '{cacheKey}' from {prefabName}: {newVerts.Count} verts, {keptSubTris[0].Length / 3} tris.");
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[ModularServerRack] Failed extracting vanilla connector '{cacheKey}' from '{prefabName}': {ex.Message}");
                return false;
            }
        }

        private static int MapVertex(
            int srcIdx,
            Vector3[] srcVerts,
            Vector3[] srcNormals,
            Vector2[] srcUvs,
            bool hasNormals,
            Matrix4x4 toLugLocal,
            Dictionary<int, int> remap,
            List<Vector3> newVerts,
            List<Vector3> newNormals,
            List<Vector2> newUvs)
        {
            if (remap.TryGetValue(srcIdx, out int existing))
                return existing;

            int dstIdx = newVerts.Count;
            remap[srcIdx] = dstIdx;
            newVerts.Add(toLugLocal.MultiplyPoint3x4(srcVerts[srcIdx]));
            newUvs.Add(srcUvs != null && srcIdx < srcUvs.Length ? srcUvs[srcIdx] : Vector2.zero);
            if (hasNormals)
            {
                Vector3 n = toLugLocal.MultiplyVector(srcNormals[srcIdx]);
                newNormals.Add(n.sqrMagnitude > 1e-8f ? n.normalized : Vector3.up);
            }
            return dstIdx;
        }

        public static bool TryReadFullMesh(
            Mesh mesh,
            out Vector3[] verts,
            out Vector3[] normals,
            out Vector2[] uvs,
            out int[][] submeshTris)
        {
            verts = null;
            normals = null;
            uvs = null;
            submeshTris = null;
            if (mesh == null || mesh.vertexCount == 0 || mesh.subMeshCount == 0) return false;

            if (mesh.isReadable)
            {
                verts = mesh.vertices;
                normals = mesh.normals;
                uvs = mesh.uv;
                submeshTris = new int[mesh.subMeshCount][];
                for (int s = 0; s < mesh.subMeshCount; s++)
                    submeshTris[s] = mesh.GetTriangles(s);
                return verts != null && verts.Length > 0;
            }

            if (!mesh.HasVertexAttribute(VertexAttribute.Position)) return false;

            int vCount = mesh.vertexCount;
            var vArr = new Vector3[vCount];
            ReadAttr(mesh, VertexAttribute.Position, (i, x, y, z) => vArr[i] = new Vector3(x, y, z));
            verts = vArr;

            if (mesh.HasVertexAttribute(VertexAttribute.TexCoord0))
            {
                var uvArr = new Vector2[vCount];
                ReadAttr(mesh, VertexAttribute.TexCoord0, (i, x, y, _) => uvArr[i] = new Vector2(x, y));
                uvs = uvArr;
            }
            else
            {
                uvs = new Vector2[vCount];
            }

            if (mesh.HasVertexAttribute(VertexAttribute.Normal))
            {
                VertexAttributeFormat nf = mesh.GetVertexAttributeFormat(VertexAttribute.Normal);
                if (nf == VertexAttributeFormat.Float32 || nf == VertexAttributeFormat.Float16)
                {
                    var nArr = new Vector3[vCount];
                    ReadAttr(mesh, VertexAttribute.Normal, (i, x, y, z) => nArr[i] = new Vector3(x, y, z));
                    normals = nArr;
                }
            }

            using (GraphicsBuffer ib = mesh.GetIndexBuffer())
            {
                byte[] raw = ReadGraphicsBufferBytes(ib);

                bool u32 = mesh.indexFormat == IndexFormat.UInt32;
                int stride = u32 ? 4 : 2;
                submeshTris = new int[mesh.subMeshCount][];
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    SubMeshDescriptor desc = mesh.GetSubMesh(s);
                    var tris = new int[desc.indexCount];
                    for (int i = 0; i < desc.indexCount; i++)
                    {
                        int off = (desc.indexStart + i) * stride;
                        tris[i] = u32 ? (int)BitConverter.ToUInt32(raw, off) : BitConverter.ToUInt16(raw, off);
                    }
                    submeshTris[s] = tris;
                }
            }

            return true;
        }

        private static void SetLayerRecursive(GameObject go, int layer)
        {
            if (go == null) return;
            go.layer = layer;
            Transform t = go.transform;
            for (int i = 0; i < t.childCount; i++)
                SetLayerRecursive(t.GetChild(i).gameObject, layer);
        }
    }
}
