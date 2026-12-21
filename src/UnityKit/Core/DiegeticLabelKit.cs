using System;
using System.Collections.Generic;
using System.Globalization;
using Assets.Scripts;
using Assets.Scripts.GridSystem;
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

            mat.enableInstancing = true;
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
            bool emissiveInk = false,
            bool attachDistanceCuller = true)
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

            if (attachDistanceCuller)
            {
                var culler = go.AddComponent<MsrStaticLabelCuller>();
                culler.MaxDistanceSqr = maxHeight >= 0.018f ? 144f : 36f; // 12m large / 6m small rear/badge text
            }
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

            bool needsClean = char.IsWhiteSpace(raw[0]) || char.IsWhiteSpace(raw[raw.Length - 1]);
            if (!needsClean)
            {
                for (int i = 0; i < raw.Length; i++)
                {
                    char ch = raw[i];
                    if (ch == '\r' || ch == '\n')
                    {
                        needsClean = true;
                        break;
                    }
                }
            }
            if (needsClean)
            {
                raw = raw.Replace('\r', ' ').Replace('\n', ' ').Trim();
                if (string.IsNullOrEmpty(raw)) return false;
            }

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
                localPosition, localRotation, maxWidth, maxHeight, inkColor, emissiveInk,
                attachDistanceCuller: false);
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
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;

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
    /// Centralized zero-GC nameplate &amp; static 3D label manager.
    /// Replaces hundreds of per-object <c>LateUpdate()</c> callbacks and <c>Camera.main</c> lookups with one
    /// tight per-frame loop that culls unreadable distant and back-facing <c>TextMesh</c> Alpha-Cutout renderers.
    /// </summary>
    internal static class MsrNameplateManager
    {
        private static readonly List<MsrLabellerNameplate> ActivePlates = new List<MsrLabellerNameplate>(256);
        private static readonly List<MsrStaticLabelCuller> ActiveStatics = new List<MsrStaticLabelCuller>(128);
        private static readonly List<MsrLabellerNameplate> DynamicPlates = new List<MsrLabellerNameplate>(16);

        private static Vector3 _lastCamPos;
        private static bool _hasLastCamPos;
        private static int _lastHwRev = -1;
        private static bool _forceFullVisibilityPass = true;
        private static int _platePollCursor;
        private static int _staticRefreshCursor;

        internal static void Register(MsrLabellerNameplate plate)
        {
            if (plate == null || plate.ManagerIndex >= 0) return;
            plate.ManagerIndex = ActivePlates.Count;
            ActivePlates.Add(plate);
            if (!plate.IsStationaryStructure)
            {
                plate.DynamicIndex = DynamicPlates.Count;
                DynamicPlates.Add(plate);
            }
            _forceFullVisibilityPass = true;
        }

        internal static void Unregister(MsrLabellerNameplate plate)
        {
            if (plate == null) return;
            int dIdx = plate.DynamicIndex;
            if (dIdx >= 0 && dIdx < DynamicPlates.Count && DynamicPlates[dIdx] == plate)
            {
                int dLast = DynamicPlates.Count - 1;
                if (dIdx != dLast)
                {
                    MsrLabellerNameplate dMoved = DynamicPlates[dLast];
                    DynamicPlates[dIdx] = dMoved;
                    if (dMoved != null) dMoved.DynamicIndex = dIdx;
                }
                DynamicPlates.RemoveAt(dLast);
            }
            plate.DynamicIndex = -1;

            int idx = plate.ManagerIndex;
            if (idx < 0 || idx >= ActivePlates.Count || ActivePlates[idx] != plate)
            {
                plate.ManagerIndex = -1;
                return;
            }

            int last = ActivePlates.Count - 1;
            if (idx != last)
            {
                MsrLabellerNameplate moved = ActivePlates[last];
                ActivePlates[idx] = moved;
                if (moved != null) moved.ManagerIndex = idx;
            }
            ActivePlates.RemoveAt(last);
            plate.ManagerIndex = -1;
        }

        internal static void RegisterStatic(MsrStaticLabelCuller culler)
        {
            if (culler == null || culler.ManagerIndex >= 0) return;
            culler.ManagerIndex = ActiveStatics.Count;
            ActiveStatics.Add(culler);
            _forceFullVisibilityPass = true;
        }

        internal static void UnregisterStatic(MsrStaticLabelCuller culler)
        {
            if (culler == null) return;
            int idx = culler.ManagerIndex;
            if (idx < 0 || idx >= ActiveStatics.Count || ActiveStatics[idx] != culler)
            {
                culler.ManagerIndex = -1;
                return;
            }

            int last = ActiveStatics.Count - 1;
            if (idx != last)
            {
                MsrStaticLabelCuller moved = ActiveStatics[last];
                ActiveStatics[idx] = moved;
                if (moved != null) moved.ManagerIndex = idx;
            }
            ActiveStatics.RemoveAt(last);
            culler.ManagerIndex = -1;
        }

        internal static void TickFrame()
        {
            if (UI.MsrUiRuntime.IsPreviewMode) return;
            if (GameManager.GameState != GameState.Running)
            {
                _hasLastCamPos = false;
                _forceFullVisibilityPass = true;
                return;
            }
            if (ActivePlates.Count == 0 && ActiveStatics.Count == 0) return;

            Camera cam = Camera.main;
            bool hasCam = cam != null;
            Vector3 camPos = hasCam ? cam.transform.position : Vector3.zero;
            int hwRev = MsrRack12U.HardwareRevision;
            bool hwChanged = hwRev != _lastHwRev;
            bool camMoved = !hasCam
                ? _hasLastCamPos
                : (!_hasLastCamPos || (camPos - _lastCamPos).sqrMagnitude >= 0.0009f); // 3 cm deadband

            if (hwChanged || camMoved || _forceFullVisibilityPass)
            {
                _lastCamPos = camPos;
                _hasLastCamPos = hasCam;
                _lastHwRev = hwRev;
                _forceFullVisibilityPass = false;

                for (int i = ActivePlates.Count - 1; i >= 0; i--)
                {
                    MsrLabellerNameplate plate = ActivePlates[i];
                    if (plate == null)
                    {
                        int last = ActivePlates.Count - 1;
                        if (i != last)
                        {
                            MsrLabellerNameplate moved = ActivePlates[last];
                            ActivePlates[i] = moved;
                            if (moved != null) moved.ManagerIndex = i;
                        }
                        ActivePlates.RemoveAt(last);
                        continue;
                    }
                    plate.TickVisibilityAndText(hasCam, camPos, refreshPose: hwChanged);
                }

                for (int i = ActiveStatics.Count - 1; i >= 0; i--)
                {
                    MsrStaticLabelCuller culler = ActiveStatics[i];
                    if (culler == null)
                    {
                        int last = ActiveStatics.Count - 1;
                        if (i != last)
                        {
                            MsrStaticLabelCuller moved = ActiveStatics[last];
                            ActiveStatics[i] = moved;
                            if (moved != null) moved.ManagerIndex = i;
                        }
                        ActiveStatics.RemoveAt(last);
                        continue;
                    }
                    culler.TickVisibility(hasCam, camPos, refreshPose: hwChanged);
                }
                return;
            }

            // Camera stationary & no hardware mount/rotate:
            // 1. Always tick non-structure dynamic items (e.g. carried portable kits / blades)
            for (int i = DynamicPlates.Count - 1; i >= 0; i--)
            {
                MsrLabellerNameplate dyn = DynamicPlates[i];
                if (dyn == null)
                {
                    int last = DynamicPlates.Count - 1;
                    if (i != last)
                    {
                        MsrLabellerNameplate moved = DynamicPlates[last];
                        DynamicPlates[i] = moved;
                        if (moved != null) moved.DynamicIndex = i;
                    }
                    DynamicPlates.RemoveAt(last);
                    continue;
                }
                dyn.TickVisibilityAndText(hasCam, camPos, refreshPose: true);
            }

            // 2. Poll a tiny rolling slice (16 plates/frame) for Labeller CustomName changes + periodic pose self-heal
            int plateCount = ActivePlates.Count;
            if (plateCount > 0)
            {
                int slice = Math.Min(plateCount, 16);
                for (int k = 0; k < slice; k++)
                {
                    if (_platePollCursor >= plateCount) _platePollCursor = 0;
                    MsrLabellerNameplate plate = ActivePlates[_platePollCursor++];
                    if (plate != null && plate.IsStationaryStructure)
                        plate.TickVisibilityAndText(hasCam, camPos, refreshPose: true);
                }
            }

            int staticCount = ActiveStatics.Count;
            if (staticCount > 0)
            {
                int slice = Math.Min(staticCount, 8);
                for (int k = 0; k < slice; k++)
                {
                    if (_staticRefreshCursor >= staticCount) _staticRefreshCursor = 0;
                    MsrStaticLabelCuller culler = ActiveStatics[_staticRefreshCursor++];
                    if (culler != null)
                        culler.TickVisibility(hasCam, camPos, refreshPose: true);
                }
            }
        }
    }

    /// <summary>
    /// Distance + backface culler for static silkscreen <c>TextMesh</c> labels (rear PWR/DATA ports, blanking badges).
    /// Managed centrally by <see cref="MsrNameplateManager"/> with zero per-object <c>LateUpdate</c> overhead.
    /// </summary>
    public sealed class MsrStaticLabelCuller : MonoBehaviour
    {
        public float MaxDistanceSqr = 36f; // 6 m default
        internal int ManagerIndex = -1;

        private MeshRenderer _renderer;
        private Thing _owner;
        private Transform _cachedTransform;
        private bool _isStationaryStructure;
        private bool _isCursorOwner;
        private bool _hasPoseCache;
        private Vector3 _cachedWorldPos;
        private Vector3 _cachedNegFwd;
        private bool _lastVisibleState;
        private bool _hasAppliedVisibleState;

        private void Awake()
        {
            _renderer = GetComponent<MeshRenderer>();
            _owner = GetComponentInParent<Thing>();
            _cachedTransform = transform;
        }

        private void OnEnable()
        {
            if (_renderer == null) _renderer = GetComponent<MeshRenderer>();
            if (_owner == null) _owner = GetComponentInParent<Thing>();
            if (_cachedTransform == null) _cachedTransform = transform;
            _isCursorOwner = _owner != null && _owner.IsCursor;
            _isStationaryStructure = _owner is Structure && !_isCursorOwner;
            _hasPoseCache = false;
            _hasAppliedVisibleState = false;
            if (_isCursorOwner && _renderer != null)
            {
                _renderer.enabled = false;
                _lastVisibleState = false;
                _hasAppliedVisibleState = true;
            }
            MsrNameplateManager.RegisterStatic(this);
        }

        private void OnDisable() => MsrNameplateManager.UnregisterStatic(this);
        private void OnDestroy() => MsrNameplateManager.UnregisterStatic(this);

        internal void TickVisibility(bool hasCam, Vector3 camPos, bool refreshPose = false)
        {
            if (_renderer == null) return;
            if (_isCursorOwner)
            {
                if (!_hasAppliedVisibleState || _lastVisibleState)
                {
                    _renderer.enabled = false;
                    _lastVisibleState = false;
                    _hasAppliedVisibleState = true;
                }
                return;
            }

            bool visible = _isStationaryStructure || _owner == null || !_owner.IsCursor;
            if (visible && hasCam)
            {
                if (!_hasPoseCache || refreshPose || !_isStationaryStructure)
                {
                    _cachedWorldPos = _cachedTransform.position;
                    _cachedNegFwd = -_cachedTransform.forward;
                    _hasPoseCache = true;
                }
                Vector3 diff = camPos - _cachedWorldPos;
                visible = diff.sqrMagnitude <= MaxDistanceSqr &&
                          Vector3.Dot(_cachedNegFwd, diff) > 0f;
            }
            if (!_hasAppliedVisibleState || _lastVisibleState != visible)
            {
                _renderer.enabled = visible;
                _lastVisibleState = visible;
                _hasAppliedVisibleState = true;
            }
        }
    }

    /// <summary>
    /// Live component synced to Thing.CustomName (Stationeers Labeller) with zero-allocation idle polling,
    /// distance culling, and backface culling so text never shows through the back of a rack.
    /// Managed centrally by <see cref="MsrNameplateManager"/> (zero per-object <c>LateUpdate</c>).
    /// </summary>
    public sealed class MsrLabellerNameplate : MonoBehaviour
    {
        public Thing Owner;
        public string DefaultLabel = "RACK 12U";
        public float MaxWidth = 0.28f;
        public float MaxHeight = 0.026f;
        public Color InkColor = Color.black;
        public bool EmissiveInk;

        internal int ManagerIndex = -1;
        internal int DynamicIndex = -1;
        internal bool IsStationaryStructure { get; private set; }

        private TextMesh _textMesh;
        private MeshRenderer _renderer;
        private Transform _cachedTransform;
        private float _maxDistSqr;
        private string _lastRawCustomName;
        private bool _hasRefreshedOnce;
        private string _lastDisplayed;
        private bool _isCursorOwner;
        private bool _hasPoseCache;
        private Vector3 _cachedWorldPos;
        private Vector3 _cachedNegFwd;
        private bool _lastVisibleState;
        private bool _hasAppliedVisibleState;

        private void Awake()
        {
            _textMesh = GetComponent<TextMesh>();
            _renderer = GetComponent<MeshRenderer>();
            _cachedTransform = transform;
            if (Owner == null) Owner = GetComponentInParent<Thing>();
            _maxDistSqr = MaxHeight >= 0.018f ? 196f : 42.25f; // 14 m rack/bench headers, 6.5 m server/blade badges
        }

        private void OnEnable()
        {
            if (_cachedTransform == null) _cachedTransform = transform;
            if (Owner == null) Owner = GetComponentInParent<Thing>();
            _maxDistSqr = MaxHeight >= 0.018f ? 196f : 42.25f;
            _isCursorOwner = Owner != null && Owner.IsCursor;
            IsStationaryStructure = Owner is Structure && !_isCursorOwner;
            _hasPoseCache = false;
            _hasAppliedVisibleState = false;
            RefreshText(force: true);
            if (_isCursorOwner && _renderer != null)
            {
                _renderer.enabled = false;
                _lastVisibleState = false;
                _hasAppliedVisibleState = true;
            }
            MsrNameplateManager.Register(this);
        }

        private void OnDisable() => MsrNameplateManager.Unregister(this);
        private void OnDestroy() => MsrNameplateManager.Unregister(this);

        internal void TickVisibilityAndText(bool hasCam, Vector3 camPos, bool refreshPose = false)
        {
            if (_textMesh == null || _renderer == null) return;
            if (_isCursorOwner)
            {
                if (!_hasAppliedVisibleState || _lastVisibleState)
                {
                    _renderer.enabled = false;
                    _lastVisibleState = false;
                    _hasAppliedVisibleState = true;
                }
                return;
            }
            if (Owner == null) Owner = GetComponentInParent<Thing>();
            if (Owner == null) return;

            bool visible = IsStationaryStructure || !Owner.IsCursor;
            if (visible && hasCam)
            {
                if (!_hasPoseCache || refreshPose || !IsStationaryStructure)
                {
                    _cachedWorldPos = _cachedTransform.position;
                    _cachedNegFwd = -_cachedTransform.forward;
                    _hasPoseCache = true;
                }
                Vector3 diff = camPos - _cachedWorldPos;
                visible = diff.sqrMagnitude <= _maxDistSqr &&
                          Vector3.Dot(_cachedNegFwd, diff) > 0f;
            }
            if (!_hasAppliedVisibleState || _lastVisibleState != visible)
            {
                _renderer.enabled = visible;
                _lastVisibleState = visible;
                _hasAppliedVisibleState = true;
            }

            if (visible)
                RefreshText(force: false);
        }

        public void RefreshText(bool force = false)
        {
            if (_textMesh == null) _textMesh = GetComponent<TextMesh>();
            if (_textMesh == null || Owner == null) return;

            // Zero-GC fast path: CustomName string reference only changes when actually renamed
            string rawCustom = Owner.CustomName;
            if (!force && _hasRefreshedOnce && ReferenceEquals(rawCustom, _lastRawCustomName))
                return;
            _lastRawCustomName = rawCustom;
            _hasRefreshedOnce = true;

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
