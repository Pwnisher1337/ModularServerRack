using System;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace ModularServerRack.UI
{
    /// <summary>
    /// Reusable pure-C# Unity uGUI + TextMeshPro widget builder for both the 3D Computer Monitor
    /// and the Fullscreen Datacenter Management Console.
    /// </summary>
    internal static class MsrUiBuilder
    {
        public static RectTransform CreateRect(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, worldPositionStays: false);
            rt.localScale = Vector3.one;
            rt.localPosition = Vector3.zero;
            rt.localRotation = Quaternion.identity;
            return rt;
        }

        public static void Stretch(RectTransform rt, float left = 0f, float top = 0f, float right = 0f, float bottom = 0f)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }

        public static Image AddImage(RectTransform rt, Color color, bool raycastTarget = false)
        {
            var img = rt.gameObject.GetComponent<Image>() ?? rt.gameObject.AddComponent<Image>();
            img.sprite = MsrUiTheme.SolidSprite;
            img.type = Image.Type.Simple;
            img.color = color;
            img.raycastTarget = raycastTarget;
            return img;
        }

        public static void AddBorder(RectTransform parent, Color borderColor)
        {
            var borderRt = CreateRect(parent, "Border");
            Stretch(borderRt);
            var le = borderRt.gameObject.AddComponent<LayoutElement>();
            le.ignoreLayout = true;

            var img = borderRt.gameObject.AddComponent<Image>();
            img.sprite = MsrUiTheme.FrameSprite;
            img.type = Image.Type.Sliced;
            img.color = borderColor;
            img.raycastTarget = false;
        }

        public static RectTransform AddPanel(
            Transform parent,
            string name,
            Color bgColor,
            Color? borderColor = null,
            bool raycastTarget = false)
        {
            var rt = CreateRect(parent, name);
            AddImage(rt, bgColor, raycastTarget);
            if (borderColor.HasValue)
                AddBorder(rt, borderColor.Value);
            return rt;
        }

        public static RectTransform AddAccentStripe(Transform parent, Color color, float height = 3f)
        {
            var rt = CreateRect(parent, "AccentStripe");
            AddImage(rt, color, raycastTarget: false);
            AddLayoutElement(rt, minHeight: height, prefHeight: height, flexWidth: 1f);
            return rt;
        }

        public static VerticalLayoutGroup AddVLayout(
            RectTransform rt,
            float spacing = 6f,
            int padLeft = 0, int padTop = 0, int padRight = 0, int padBottom = 0,
            TextAnchor childAlignment = TextAnchor.UpperLeft,
            bool controlW = true, bool controlH = true,
            bool forceExpandW = true, bool forceExpandH = false)
        {
            var v = rt.gameObject.AddComponent<VerticalLayoutGroup>();
            v.spacing = spacing;
            v.padding = new RectOffset(padLeft, padRight, padTop, padBottom);
            v.childAlignment = childAlignment;
            v.childControlWidth = controlW;
            v.childControlHeight = controlH;
            v.childForceExpandWidth = forceExpandW;
            v.childForceExpandHeight = forceExpandH;
            return v;
        }

        public static HorizontalLayoutGroup AddHLayout(
            RectTransform rt,
            float spacing = 6f,
            int padLeft = 0, int padTop = 0, int padRight = 0, int padBottom = 0,
            TextAnchor childAlignment = TextAnchor.MiddleLeft,
            bool controlW = true, bool controlH = true,
            bool forceExpandW = false, bool forceExpandH = true)
        {
            var h = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = spacing;
            h.padding = new RectOffset(padLeft, padRight, padTop, padBottom);
            h.childAlignment = childAlignment;
            h.childControlWidth = controlW;
            h.childControlHeight = controlH;
            h.childForceExpandWidth = forceExpandW;
            h.childForceExpandHeight = forceExpandH;
            return h;
        }

        public static LayoutElement AddLayoutElement(
            RectTransform rt,
            float? minWidth = null, float? prefWidth = null, float? flexWidth = null,
            float? minHeight = null, float? prefHeight = null, float? flexHeight = null)
        {
            var le = rt.gameObject.GetComponent<LayoutElement>() ?? rt.gameObject.AddComponent<LayoutElement>();
            if (minWidth.HasValue) le.minWidth = minWidth.Value;
            if (prefWidth.HasValue) le.preferredWidth = prefWidth.Value;
            if (flexWidth.HasValue) le.flexibleWidth = flexWidth.Value;
            if (minHeight.HasValue) le.minHeight = minHeight.Value;
            if (prefHeight.HasValue) le.preferredHeight = prefHeight.Value;
            if (flexHeight.HasValue) le.flexibleHeight = flexHeight.Value;
            return le;
        }

        public static TextMeshProUGUI AddLabel(
            Transform parent,
            string text,
            float fontSize,
            Color color,
            TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft,
            bool bold = false,
            bool mono = false,
            bool wrap = false)
        {
            var rt = CreateRect(parent, "Label");
            var tmp = rt.gameObject.AddComponent<TextMeshProUGUI>();
            TMP_FontAsset font = mono ? MsrUiTheme.MonoFont : MsrUiTheme.PrimaryFont;
            if (font != null) tmp.font = font;
            tmp.text = text ?? string.Empty;
            tmp.fontSize = fontSize;
            tmp.color = color;
            tmp.alignment = align;
            tmp.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
            tmp.enableWordWrapping = wrap;
            tmp.overflowMode = wrap ? TextOverflowModes.Overflow : TextOverflowModes.Ellipsis;
            tmp.raycastTarget = false;
            return tmp;
        }

        public static Button AddButton(
            Transform parent,
            string text,
            Color bgColor,
            Color hoverColor,
            Color textColor,
            float fontSize,
            UnityAction onClick,
            Color? borderColor = null,
            bool bold = true,
            TextAlignmentOptions align = TextAlignmentOptions.Center)
        {
            var rt = CreateRect(parent, "Btn_" + text);
            Image bg = AddImage(rt, Color.white, raycastTarget: true);
            if (borderColor.HasValue)
                AddBorder(rt, borderColor.Value);

            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = bg;
            btn.transition = Selectable.Transition.ColorTint;
            var colors = btn.colors;
            colors.normalColor = bgColor;
            colors.highlightedColor = hoverColor;
            colors.pressedColor = new Color(bgColor.r * 0.78f, bgColor.g * 0.78f, bgColor.b * 0.78f, 1f);
            colors.selectedColor = hoverColor;
            colors.disabledColor = MsrUiTheme.StatusOffBg;
            colors.colorMultiplier = 1f;
            colors.fadeDuration = 0.06f;
            btn.colors = colors;
            // Apply initial normalColor immediately so freshly created buttons never flash white for 60ms!
            bg.CrossFadeColor(bgColor, 0f, ignoreTimeScale: true, useAlpha: true);

            if (onClick != null)
                btn.onClick.AddListener(onClick);

            var lbl = AddLabel(rt, text, fontSize, textColor, align, bold: bold);
            Stretch(lbl.rectTransform, left: 10f, top: 2f, right: 10f, bottom: 2f);
            return btn;
        }

        public static (RectTransform root, TextMeshProUGUI label, Image bg) AddBadge(
            Transform parent,
            string text,
            Color bgColor,
            Color textColor,
            float fontSize = 12f,
            float prefWidth = 76f,
            float prefHeight = 22f,
            Color? borderColor = null)
        {
            var rt = CreateRect(parent, "Badge");
            Image bg = AddImage(rt, bgColor, raycastTarget: false);
            if (borderColor.HasValue)
                AddBorder(rt, borderColor.Value);
            AddLayoutElement(rt, minWidth: prefWidth, prefWidth: prefWidth, minHeight: prefHeight, prefHeight: prefHeight);

            var lbl = AddLabel(rt, text, fontSize, textColor, TextAlignmentOptions.Center, bold: true, mono: true);
            Stretch(lbl.rectTransform, left: 4f, top: 1f, right: 4f, bottom: 1f);
            return (rt, lbl, bg);
        }

        public static (RectTransform root, Image fill) AddProgressBar(
            Transform parent,
            Color fillColor,
            float height = 8f)
        {
            var rt = AddPanel(parent, "ProgressBar", MsrUiTheme.BgInset, MsrUiTheme.BorderSubtle);
            AddLayoutElement(rt, minHeight: height, prefHeight: height, flexWidth: 1f);

            var fillRt = CreateRect(rt, "Fill");
            fillRt.anchorMin = new Vector2(0f, 0f);
            fillRt.anchorMax = new Vector2(0f, 1f);
            fillRt.offsetMin = new Vector2(1f, 1f);
            fillRt.offsetMax = new Vector2(-1f, -1f);
            Image fillImg = AddImage(fillRt, fillColor, raycastTarget: false);
            return (rt, fillImg);
        }

        public static void SetProgressBarFill(Image fill, float fraction, Color? color = null)
        {
            if (fill == null) return;
            float clamped = Mathf.Clamp01(fraction);
            fill.rectTransform.anchorMax = new Vector2(clamped, 1f);
            if (color.HasValue) fill.color = color.Value;
        }

        public static (ScrollRect scrollRect, RectTransform content) AddScrollView(
            Transform parent,
            string name,
            float spacing = 6f,
            int padding = 6)
        {
            var root = CreateRect(parent, name);
            AddImage(root, MsrUiTheme.BgInset, raycastTarget: true);
            AddBorder(root, MsrUiTheme.BorderSubtle);

            var scroll = root.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 36f;

            var viewport = CreateRect(root, "Viewport");
            Stretch(viewport, left: 2f, top: 2f, right: 14f, bottom: 2f);
            viewport.gameObject.AddComponent<RectMask2D>();
            AddImage(viewport, new Color(0f, 0f, 0f, 0.001f), raycastTarget: true);

            var content = CreateRect(viewport, "Content");
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.offsetMin = Vector2.zero;
            content.offsetMax = Vector2.zero;

            AddVLayout(content, spacing: spacing, padLeft: padding, padTop: padding, padRight: padding, padBottom: padding,
                childAlignment: TextAnchor.UpperLeft, controlW: true, controlH: true, forceExpandW: true, forceExpandH: false);
            var fitter = content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;

            // Slim vertical scrollbar on right edge
            var sbRt = CreateRect(root, "Scrollbar");
            sbRt.anchorMin = new Vector2(1f, 0f);
            sbRt.anchorMax = new Vector2(1f, 1f);
            sbRt.offsetMin = new Vector2(-12f, 2f);
            sbRt.offsetMax = new Vector2(-2f, -2f);
            AddImage(sbRt, MsrUiTheme.BgSidebar, raycastTarget: true);

            var slideArea = CreateRect(sbRt, "SlidingArea");
            Stretch(slideArea, left: 1f, top: 1f, right: 1f, bottom: 1f);

            var handleRt = CreateRect(slideArea, "Handle");
            Stretch(handleRt);
            Image handleImg = AddImage(handleRt, MsrUiTheme.BorderStrong, raycastTarget: true);

            var sb = sbRt.gameObject.AddComponent<Scrollbar>();
            sb.handleRect = handleRt;
            sb.targetGraphic = handleImg;
            sb.direction = Scrollbar.Direction.BottomToTop;

            scroll.viewport = viewport;
            scroll.content = content;
            scroll.verticalScrollbar = sb;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;

            return (scroll, content);
        }

        public static void ClearChildren(Transform parent)
        {
            if (parent == null) return;
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                Transform child = parent.GetChild(i);
                child.gameObject.SetActive(false);
                child.SetParent(null, worldPositionStays: false);
                UnityEngine.Object.Destroy(child.gameObject);
            }
        }
    }
}
