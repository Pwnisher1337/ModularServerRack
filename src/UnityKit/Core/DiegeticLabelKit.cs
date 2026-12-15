using System;
using System.Collections.Generic;
using System.Globalization;
using Assets.Scripts;
using Assets.Scripts.Inventory;
using Assets.Scripts.Localization2;
using Assets.Scripts.Objects;
using Assets.Scripts.Objects.Items;
using UnityEngine;
using UnityEngine.Rendering;

namespace ModularServerRack
{
    /// <summary>
    /// Reusable Stationeers 3D Diegetic Text & Labeller Nameplate Kit.
    /// Zero external font assets: uses Unity's built-in font with a depth-tested Standard Cutout material
    /// so silkscreen labels and Labeller nameplates never bleed through walls or racks.
    ///
    /// Convention (matches RackSpecs):
    ///   - Front face (-Z): pass Quaternion.identity  (reads left-to-right facing -Z)
    ///   - Rear face  (+Z): pass Quaternion.Euler(0f, 180f, 0f) (reads left-to-right facing +Z)
    /// </summary>
    public static class DiegeticLabelKit
    {
        private static Font _cachedFont;
        private static readonly Dictionary<Color32, Material> MatteInkCache = new Dictionary<Color32, Material>();
        private static readonly Dictionary<Color32, Material> EmissiveInkCache = new Dictionary<Color32, Material>();

        public static Font ResolveBuiltinFont()
        {
            if (_cachedFont != null) return _cachedFont;
            string[] names = { "LegacyRuntime.ttf", "Arial.ttf" };
            for (int i = 0; i < names.Length; i++)
            {
                try
                {
                    Font f = Resources.GetBuiltinResource<Font>(names[i]);
                    if (f != null)
                    {
                        _cachedFont = f;
                        return _cachedFont;
                    }
                }
                catch { }
            }
            Font[] loaded = Resources.FindObjectsOfTypeAll<Font>();
            if (loaded != null && loaded.Length > 0)
                _cachedFont = loaded[0];
            return _cachedFont;
        }

        /// <summary>
        /// Depth-tested alpha-cutout font material (prevents default GUI/Text Shader wall bleed-through!).
        /// Note: Unity built-in fonts use Alpha8 textures on D3D11 (RGB = 0, A = glyph), so matte ink is crisp black;
        /// for bright silkscreen ink on dark bezels, pass emissive = true so _EmissionColor tints the cutout glyph.
        /// </summary>
        public static Material GetDepthTextMaterial(Font font, Color inkColor, bool emissive)
        {
            if (font == null || VanillaKitbash.IsHeadless) return null;
            Color32 key = inkColor;
            var cache = emissive ? EmissiveInkCache : MatteInkCache;
            if (cache.TryGetValue(key, out Material cached) && cached != null)
            {
                if (font.material != null && font.material.mainTexture != null)
                    cached.mainTexture = font.material.mainTexture;
                return cached;
            }

            Shader shader = Shader.Find("Standard");
            if (shader == null) return font.material;

            var mat = new Material(shader)
            {
                name = emissive ? $"MSR_EmissiveSilkscreen_{key.r}_{key.g}_{key.b}" : "MSR_MatteLabelInk",
                hideFlags = HideFlags.HideAndDontSave,
                color = emissive ? Color.black : inkColor
            };

            mat.SetFloat("_Mode", 1f);
            mat.SetOverrideTag("RenderType", "TransparentCutout");
            mat.SetFloat("_Cutoff", 0.25f);
            mat.SetInt("_SrcBlend", (int)BlendMode.One);
            mat.SetInt("_DstBlend", (int)BlendMode.Zero);
            mat.SetInt("_ZWrite", 1);
            mat.renderQueue = 2450;
            mat.EnableKeyword("_ALPHATEST_ON");
            mat.DisableKeyword("_ALPHABLEND_ON");
            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            mat.SetFloat("_Glossiness", 0f);
            mat.SetFloat("_Metallic", 0f);
            mat.SetFloat("_SpecularHighlights", 0f);
            mat.SetFloat("_GlossyReflections", 0f);
            mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            mat.EnableKeyword("_GLOSSYREFLECTIONS_OFF");

            if (emissive)
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", inkColor);
            }
            else
            {
                mat.DisableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", Color.black);
            }

            if (font.material != null && font.material.mainTexture != null)
                mat.mainTexture = font.material.mainTexture;

            cache[key] = mat;
            return mat;
        }

        /// <summary>
        /// Attaches a crisp static silkscreen text legend auto-fitted inside (maxWidth x maxHeight).
        /// </summary>
        public static GameObject AttachStaticText(
            Transform parent,
            int layer,
            string name,
            string text,
            Vector3 localPosition,
            Quaternion localRotation,
            float maxWidth,
            float maxHeight,
            Color? inkColor = null,
            bool emissiveInk = false)
        {
            if (VanillaKitbash.IsHeadless || parent == null) return null;
            Font font = ResolveBuiltinFont();
            if (font == null) return null;

            var go = new GameObject(name);
            go.transform.SetParent(parent, worldPositionStays: false);
            go.transform.localPosition = localPosition;
            go.transform.localRotation = localRotation;
            go.transform.localScale = Vector3.one;
            go.layer = layer;

            var tm = go.AddComponent<TextMesh>();
            tm.font = font;
            tm.fontSize = 84;
            tm.fontStyle = FontStyle.Bold;
            tm.characterSize = 0.01f;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.richText = false;
            tm.color = inkColor ?? Color.black;
            tm.text = text ?? string.Empty;

            ApplyDepthMaterialAndFit(tm, maxWidth, maxHeight, inkColor ?? Color.black, emissiveInk);
            return go;
        }

        /// <summary>
        /// Standard Stationeers Labeller AttackWith handler (matches vanilla Device &amp; ItemRenamable).
        /// Returns true if the player is attacking with a Labeller tool.
        /// </summary>
        public static bool TryHandleLabellerAttack(
            Thing target, Attack attack, bool doAction, out Thing.DelayedActionInstance action)
        {
            action = null;
            if (target == null || !(attack.SourceItem is Labeller labeller))
                return false;

            action = new Thing.DelayedActionInstance
            {
                Duration = 0f,
                ActionMessage = ActionStrings.Rename
            };
            if (!labeller.OnOff)
            {
                action = action.Fail(GameStrings.DeviceNotOn);
                return true;
            }
            if (!labeller.IsOperable)
            {
                action = action.Fail(GameStrings.DeviceNoPower);
                return true;
            }
            if (!doAction)
                return true;

            labeller.Rename(target);
            return true;
        }

        /// <summary>
        /// Extracts a real player-assigned CustomName (returning false if unset or reset back to default).
        /// </summary>
        public static bool TryGetCustomLabel(Thing owner, out string cleaned)
        {
            cleaned = null;
            if (owner == null) return false;

            string raw = owner.CustomName;
            if (string.IsNullOrWhiteSpace(raw)) return false;

            raw = raw.Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (string.IsNullOrEmpty(raw)) return false;

            if (string.Equals(raw, owner.PrefabName, StringComparison.Ordinal))
                return false;

            if (MsrPrefabNames.DisplayNames.TryGetValue(owner.PrefabName ?? "", out string defDisp) &&
                string.Equals(raw, defDisp, StringComparison.Ordinal))
                return false;

            // Treat Compute Server <-> Kit (2U Compute Server) default strings as non-custom so clearing
            // a Labeller dialog resets cleanly regardless of whether it happened mounted or carried!
            if (owner is MsrComputeServer || owner is MsrPortableComputeServer)
            {
                if (string.Equals(raw, "2U Compute Server", StringComparison.Ordinal) ||
                    string.Equals(raw, "Kit (2U Compute Server)", StringComparison.Ordinal) ||
                    string.Equals(raw, "COMPUTE 2U", StringComparison.Ordinal) ||
                    raw.StartsWith("2U Compute Server (", StringComparison.Ordinal) ||
                    string.Equals(raw, "1U Compute Server", StringComparison.Ordinal) ||
                    string.Equals(raw, "Kit (1U Compute Server)", StringComparison.Ordinal) ||
                    string.Equals(raw, "COMPUTE 1U", StringComparison.Ordinal) ||
                    raw.StartsWith("1U Compute Server (", StringComparison.Ordinal) ||
                    string.Equals(raw, "Blade S1", StringComparison.Ordinal) ||
                    string.Equals(raw, "BLADE S1", StringComparison.Ordinal) ||
                    raw.StartsWith("Blade S1 (", StringComparison.Ordinal) ||
                    raw.StartsWith("Compute Blade S1", StringComparison.Ordinal) ||
                    string.Equals(raw, "Blade H2", StringComparison.Ordinal) ||
                    string.Equals(raw, "BLADE H2", StringComparison.Ordinal) ||
                    raw.StartsWith("Blade H2 (", StringComparison.Ordinal) ||
                    raw.StartsWith("Compute Blade H2", StringComparison.Ordinal) ||
                    string.Equals(raw, "Blade G1", StringComparison.Ordinal) ||
                    string.Equals(raw, "BLADE G1", StringComparison.Ordinal) ||
                    raw.StartsWith("Blade G1 (", StringComparison.Ordinal) ||
                    raw.StartsWith("Compute Blade G1", StringComparison.Ordinal))
                {
                    return false;
                }
            }

            cleaned = raw;
            return true;
        }

        /// <summary>
        /// Attaches a live Stationeers Labeller-reactive physical nameplate to any Thing.
        /// Automatically updates and auto-fits whenever the player renames the structure with a Labeller!
        /// </summary>
        public static GameObject AttachLabellerNameplate(
            Thing owner,
            Transform parent,
            string name,
            string defaultLabel,
            Vector3 localPosition,
            Quaternion localRotation,
            float maxWidth,
            float maxHeight,
            Color? inkColor = null,
            bool emissiveInk = false)
        {
            GameObject go = AttachStaticText(
                parent, owner.gameObject.layer, name, defaultLabel,
                localPosition, localRotation, maxWidth, maxHeight, inkColor, emissiveInk);
            if (go == null) return null;

            var plate = go.AddComponent<MsrLabellerNameplate>();
            plate.Owner = owner;
            plate.DefaultLabel = defaultLabel;
            plate.MaxWidth = maxWidth;
            plate.MaxHeight = maxHeight;
            plate.InkColor = inkColor ?? Color.black;
            plate.EmissiveInk = emissiveInk;
            return go;
        }

        internal static void ApplyDepthMaterialAndFit(
            TextMesh tm, float maxWidth, float maxHeight, Color inkColor, bool emissiveInk)
        {
            if (tm == null) return;
            var mr = tm.GetComponent<MeshRenderer>();
            if (mr == null) return;

            Material mat = GetDepthTextMaterial(tm.font, inkColor, emissiveInk);
            if (mat != null) mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;

            tm.transform.localScale = Vector3.one;
            Vector3 sz = mr.localBounds.size;
            if (sz.x > 1e-4f && sz.y > 1e-4f)
            {
                float scale = Mathf.Min(maxWidth / sz.x, maxHeight / sz.y);
                tm.transform.localScale = Vector3.one * scale;
            }
        }
    }

    /// <summary>
    /// Live component synced to Thing.CustomName (Stationeers Labeller) with zero-allocation idle polling
    /// and backface culling so text never shows through the back of a rack.
    /// </summary>
    public sealed class MsrLabellerNameplate : MonoBehaviour
    {
        public Thing Owner;
        public string DefaultLabel = "RACK 12U";
        public float MaxWidth = 0.28f;
        public float MaxHeight = 0.026f;
        public Color InkColor = Color.black;
        public bool EmissiveInk;

        private TextMesh _textMesh;
        private MeshRenderer _renderer;
        private string _lastDisplayed;

        private void Awake()
        {
            _textMesh = GetComponent<TextMesh>();
            _renderer = GetComponent<MeshRenderer>();
            if (Owner == null) Owner = GetComponentInParent<Thing>();
        }

        private void OnEnable()
        {
            RefreshText(force: true);
        }

        private void LateUpdate()
        {
            if (_textMesh == null || _renderer == null) return;
            if (Owner == null) Owner = GetComponentInParent<Thing>();
            if (Owner == null) return;

            // Hide on ghost placement cursors and when viewed from behind
            bool visible = !Owner.IsCursor;
            if (visible)
            {
                Camera cam = Camera.main;
                if (cam != null)
                {
                    // TextMesh front normal is -transform.forward (facing -Z in local space)
                    visible = Vector3.Dot(-transform.forward, cam.transform.position - transform.position) > 0f;
                }
            }
            if (_renderer.enabled != visible)
                _renderer.enabled = visible;

            if (visible)
                RefreshText(force: false);
        }

        public void RefreshText(bool force = false)
        {
            if (_textMesh == null) _textMesh = GetComponent<TextMesh>();
            if (_textMesh == null || Owner == null) return;

            string formatted;
            if (!DiegeticLabelKit.TryGetCustomLabel(Owner, out string raw))
            {
                formatted = DefaultLabel;
            }
            else
            {
                var si = new StringInfo(raw);
                formatted = si.LengthInTextElements <= 24 ? raw : si.SubstringByTextElements(0, 23) + "...";
            }

            if (!force && string.Equals(formatted, _lastDisplayed, StringComparison.Ordinal))
                return;

            _lastDisplayed = formatted;
            _textMesh.text = formatted;
            DiegeticLabelKit.ApplyDepthMaterialAndFit(_textMesh, MaxWidth, MaxHeight, InkColor, EmissiveInk);
        }
    }
}
