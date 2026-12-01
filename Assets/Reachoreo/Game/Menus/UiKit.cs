using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Reachoreo
{
    /// <summary>
    /// Small helpers that build Reachoreo's in-VR interface from code: calm dark panels, coral
    /// for what's selected, rounded cards, readable text. Units are pixels on a world-space canvas
    /// scaled so 1 px = 1 mm.
    /// </summary>
    public static class UiKit
    {
        // Bauhaus primaries on a warm near-black: red for what matters, blue for information, yellow for "you're pointing here".
        public static readonly Color Bg = new Color(0.075f, 0.075f, 0.085f, 1f);
        public static readonly Color Card = new Color(0.17f, 0.17f, 0.19f, 1f);
        public static readonly Color CardDim = new Color(0.13f, 0.13f, 0.145f, 1f);
        public static readonly Color Coral = new Color(0.90f, 0.29f, 0.22f, 1f);
        public static readonly Color Teal = new Color(0.23f, 0.45f, 0.82f, 1f);
        public static readonly Color Ink = new Color(0.95f, 0.94f, 0.92f, 1f);
        public static readonly Color Mute = new Color(0.66f, 0.65f, 0.63f, 1f);
        public static readonly Color Faint = new Color(0.42f, 0.42f, 0.44f, 1f);
        public static readonly Color Good = new Color(0.45f, 0.78f, 0.52f, 1f);
        public static readonly Color Warn = new Color(0.98f, 0.79f, 0.20f, 1f);
        public static readonly Color Cream = new Color(0.96f, 0.93f, 0.86f, 1f);

        static Sprite rounded, circle, triangle;

        /// <summary>A white disc (for Bauhaus circles and round badges).</summary>
        public static Sprite Circle => circle != null ? circle : (circle = Shape(128, (x, y) => 63.5f - Mathf.Sqrt((x - 63.5f) * (x - 63.5f) + (y - 63.5f) * (y - 63.5f)) + 0.5f));

        /// <summary>A white triangle pointing up.</summary>
        public static Sprite Triangle => triangle != null ? triangle : (triangle = Shape(128, (x, y) =>
        {
            float half = 64f * (1f - y / 127f);   // the base at the bottom (y = 0), the point at the top
            return Mathf.Min(half - Mathf.Abs(x - 63.5f), y) + 0.5f;
        }));

        static Sprite Shape(int s, System.Func<float, float, float> inside)
        {
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[s * s];
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                    px[y * s + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(inside(x, y)) * 255));
            tex.SetPixels32(px); tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, s, s), new Vector2(0.5f, 0.5f), 100f);
        }

        /// <summary>Turns a shape into a strip along the top edge of its parent (a Bauhaus accent line).</summary>
        public static RectTransform SetTopStrip(this RectTransform r, float h = 6f, float inset = 14f)
        {
            r.anchorMin = new Vector2(0f, 1f); r.anchorMax = new Vector2(1f, 1f); r.pivot = new Vector2(0.5f, 1f);
            r.sizeDelta = new Vector2(-2f * inset, h); r.anchoredPosition = Vector2.zero;
            return r;
        }

        /// <summary>A plain shape (Circle or Triangle sprite) of a size, colour and position, ignored by layouts.</summary>
        public static Image Deco(Transform parent, Sprite sprite, Color c, Vector2 size, Vector2 pos, float angle = 0f)
        {
            var rt = Box(parent, "Deco");
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f); rt.sizeDelta = size; rt.anchoredPosition = pos;
            rt.localRotation = Quaternion.Euler(0, 0, angle);
            rt.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            var img = rt.gameObject.AddComponent<Image>(); img.sprite = sprite; img.color = c; img.raycastTarget = false;
            return img;
        }

        /// <summary>A white rounded rectangle, 9-sliced, made at run time (no image files needed).</summary>
        public static Sprite Rounded
        {
            get
            {
                if (rounded != null) return rounded;
                const int s = 64, r = 18;
                var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                var px = new Color32[s * s];
                for (int y = 0; y < s; y++)
                    for (int x = 0; x < s; x++)
                    {
                        float dx = Mathf.Max(r - x - 0.5f, 0f, x + 0.5f - (s - r));
                        float dy = Mathf.Max(r - y - 0.5f, 0f, y + 0.5f - (s - r));
                        float a = Mathf.Clamp01(r - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f);
                        px[y * s + x] = new Color32(255, 255, 255, (byte)(a * 255));
                    }
                tex.SetPixels32(px); tex.Apply();
                rounded = Sprite.Create(tex, new Rect(0, 0, s, s), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(r, r, r, r));
                return rounded;
            }
        }

        public static Canvas WorldCanvas(Transform parent, string name, Vector2 sizePx, Vector3 localPos, Quaternion localRot)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.sizeDelta = sizePx; rt.localPosition = localPos; rt.localRotation = localRot; rt.localScale = Vector3.one * 0.001f;
            var c = go.AddComponent<Canvas>(); c.renderMode = RenderMode.WorldSpace;
            go.AddComponent<CanvasScaler>().dynamicPixelsPerUnit = 3f;
            go.AddComponent<UnityEngine.XR.Interaction.Toolkit.UI.TrackedDeviceGraphicRaycaster>();
            return c;
        }

        public static RectTransform Box(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        public static void Stretch(RectTransform rt, float inset = 0f)
        {
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(inset, inset); rt.offsetMax = new Vector2(-inset, -inset);
        }

        public static Image Fill(RectTransform rt, Color c, bool roundedCorners = true)
        {
            var img = rt.gameObject.AddComponent<Image>();
            if (roundedCorners) { img.sprite = Rounded; img.type = Image.Type.Sliced; }
            img.color = c;
            return img;
        }

        public static LayoutElement Size(Component c, float w = -1, float h = -1, float flexW = -1, float flexH = -1)
        {
            var le = c.GetComponent<LayoutElement>() ?? c.gameObject.AddComponent<LayoutElement>();
            if (w >= 0) { le.minWidth = w; le.preferredWidth = w; }
            if (h >= 0) { le.minHeight = h; le.preferredHeight = h; }
            if (flexW >= 0) le.flexibleWidth = flexW;
            if (flexH >= 0) le.flexibleHeight = flexH;
            return le;
        }

        public static RectTransform VStack(Transform parent, string name, float spacing = 12, int pad = 0, TextAnchor align = TextAnchor.UpperLeft)
        {
            var rt = Box(parent, name);
            var v = rt.gameObject.AddComponent<VerticalLayoutGroup>();
            v.spacing = spacing; v.padding = new RectOffset(pad, pad, pad, pad); v.childAlignment = align;
            v.childControlWidth = true; v.childControlHeight = true; v.childForceExpandWidth = true; v.childForceExpandHeight = false;
            return rt;
        }

        public static RectTransform HStack(Transform parent, string name, float spacing = 12, int pad = 0, TextAnchor align = TextAnchor.MiddleLeft)
        {
            var rt = Box(parent, name);
            var h = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = spacing; h.padding = new RectOffset(pad, pad, pad, pad); h.childAlignment = align;
            h.childControlWidth = true; h.childControlHeight = true; h.childForceExpandWidth = false; h.childForceExpandHeight = false;
            return rt;
        }

        /// <summary>Empty space that grows along a row (horizontal) or a column (vertical).</summary>
        public static RectTransform Spacer(Transform parent, bool vertical = false)
        {
            var rt = Box(parent, "Spacer");
            if (vertical) Size(rt, flexW: 0, flexH: 1); else Size(rt, flexW: 1, flexH: 0);
            return rt;
        }

        public static TextMeshProUGUI Text(Transform parent, string text, float size = 24, Color? color = null, bool bold = false,
                                           TextAlignmentOptions align = TextAlignmentOptions.TopLeft)
        {
            var rt = Box(parent, "Text");
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            t.font = TMP_Settings.defaultFontAsset;
            t.text = text; t.fontSize = size; t.color = color ?? Ink;
            t.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
            t.alignment = align; t.textWrappingMode = TextWrappingModes.Normal; t.raycastTarget = false;
            return t;
        }

        public enum Style { Primary, Secondary, Quiet }

        public enum Icon { Target, Exit }

        /// <summary>A round icon button (drawn with simple shapes, no font glyphs) with a small caption under it.</summary>
        public static Button IconButton(Transform parent, Icon icon, string caption, Action onClick, float size = 64)
        {
            var col = VStack(parent, "Icon " + caption, 4, 0, TextAnchor.UpperCenter); Size(col, size + 24, size + 28);
            col.GetComponent<VerticalLayoutGroup>().childForceExpandWidth = false;
            var rt = Box(col, "Button"); Size(rt, size, size);
            var img = Fill(rt, Card);
            var b = rt.gameObject.AddComponent<Button>();
            b.targetGraphic = img;
            var cb = b.colors; cb.normalColor = Color.white; cb.highlightedColor = new Color(1.25f, 1.25f, 1.25f, 1f);
            cb.pressedColor = new Color(0.8f, 0.8f, 0.8f, 1f); cb.selectedColor = Color.white; cb.fadeDuration = 0.08f;
            b.colors = cb;
            var nav = b.navigation; nav.mode = Navigation.Mode.None; b.navigation = nav;
            if (onClick != null) b.onClick.AddListener(() => onClick());
            var fx = rt.gameObject.AddComponent<ButtonFx>(); fx.accent = false; fx.hoverScale = 1.1f;
            RectTransform Bar(float w, float h, float angle, Color c)
            {
                var r = Box(rt, "Shape"); r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f); r.sizeDelta = new Vector2(w, h);
                r.localRotation = Quaternion.Euler(0f, 0f, angle);
                var i = Fill(r, c, false); i.raycastTarget = false;
                return r;
            }
            if (icon == Icon.Target)
            {
                // A ring with a cross through it: "line me up on the mark".
                var ring = Box(rt, "Ring"); ring.anchorMin = ring.anchorMax = new Vector2(0.5f, 0.5f); ring.sizeDelta = new Vector2(size * 0.62f, size * 0.62f);
                Fill(ring, Coral).raycastTarget = false;
                var hole = Box(ring, "Hole"); Stretch(hole, size * 0.07f); Fill(hole, Card).raycastTarget = false;
                Bar(size * 0.8f, size * 0.06f, 0f, Coral); Bar(size * 0.8f, size * 0.06f, 90f, Coral);
                var dot = Box(rt, "Dot"); dot.anchorMin = dot.anchorMax = new Vector2(0.5f, 0.5f); dot.sizeDelta = new Vector2(size * 0.16f, size * 0.16f);
                Fill(dot, Ink).raycastTarget = false;
            }
            else
            {
                Bar(size * 0.6f, size * 0.1f, 45f, Ink); Bar(size * 0.6f, size * 0.1f, -45f, Ink);
            }
            var t = Text(col, caption, 15, Mute, false, TextAlignmentOptions.Center); Size(t, size + 24, 20);
            return b;
        }

        public static Button Button(Transform parent, string label, Action onClick, Style style = Style.Secondary, float w = -1, float h = 64, float fontSize = 24)
        {
            var rt = Box(parent, "Button " + label);
            var img = Fill(rt, style == Style.Primary ? Coral : style == Style.Secondary ? Card : new Color(1, 1, 1, 0.04f));
            var b = rt.gameObject.AddComponent<Button>();
            b.targetGraphic = img;
            var cb = b.colors; cb.normalColor = Color.white; cb.highlightedColor = new Color(1.18f, 1.18f, 1.18f, 1f);
            cb.pressedColor = new Color(0.8f, 0.8f, 0.8f, 1f); cb.selectedColor = Color.white; cb.disabledColor = new Color(1, 1, 1, 0.35f); cb.fadeDuration = 0.08f;
            b.colors = cb;
            var nav = b.navigation; nav.mode = Navigation.Mode.None; b.navigation = nav;
            if (onClick != null) b.onClick.AddListener(() => onClick());
            var fx = rt.gameObject.AddComponent<ButtonFx>();
            fx.clickSound = style == Style.Primary ? UiSounds.Kind.Confirm : UiSounds.Kind.Click;
            if (h >= 120) fx.hoverScale = 1.02f;   // big cards grow less
            var t = Text(rt, label, fontSize, Ink, true, TextAlignmentOptions.Center);
            Stretch((RectTransform)t.transform, 6);
            t.name = "Label";
            Size(rt, w, h, w < 0 ? 1 : 0);
            return b;
        }

        public static void SetLabel(Button b, string label)
        {
            var t = b.transform.Find("Label")?.GetComponent<TextMeshProUGUI>();
            if (t != null) t.text = label;
        }

        public static void SetSelected(Button b, bool on, Color? onColor = null)
        {
            var c = on ? (onColor ?? Coral) : Card;
            var fx = b.GetComponent<ButtonFx>();
            if (fx != null) { fx.Tint(c); return; }
            var img = b.targetGraphic as Image;
            if (img != null) img.color = c;
        }

        public static Slider Slider(Transform parent, float value, Action<float> onChange)
        {
            var root = Box(parent, "Slider");
            Size(root, h: 48, flexW: 1);
            var bg = Box(root, "Track"); bg.anchorMin = new Vector2(0, 0.5f); bg.anchorMax = new Vector2(1, 0.5f); bg.sizeDelta = new Vector2(0, 12);
            Fill(bg, new Color(1f, 1f, 1f, 0.12f)).raycastTarget = true;
            var fillArea = Box(root, "Fill Area"); fillArea.anchorMin = new Vector2(0, 0.5f); fillArea.anchorMax = new Vector2(1, 0.5f);
            fillArea.offsetMin = new Vector2(0, -6); fillArea.offsetMax = new Vector2(0, 6);
            var fill = Box(fillArea, "Fill"); fill.anchorMin = Vector2.zero; fill.anchorMax = new Vector2(0, 1); fill.offsetMin = Vector2.zero; fill.offsetMax = Vector2.zero;
            Fill(fill, Coral);
            var handleArea = Box(root, "Handle Area"); Stretch(handleArea); handleArea.offsetMin = new Vector2(18, 0); handleArea.offsetMax = new Vector2(-18, 0);
            var handle = Box(handleArea, "Handle"); handle.sizeDelta = new Vector2(34, -12);
            var himg = Fill(handle, Ink);
            var s = root.gameObject.AddComponent<Slider>();
            s.fillRect = fill; s.handleRect = handle; s.targetGraphic = himg; s.direction = UnityEngine.UI.Slider.Direction.LeftToRight;
            s.minValue = 0; s.maxValue = 1; s.value = value;
            var nav = s.navigation; nav.mode = Navigation.Mode.None; s.navigation = nav;
            s.onValueChanged.AddListener(v => { onChange(v); UiSounds.Play(UiSounds.Kind.Tick, 0.5f); });
            return s;
        }

        /// <summary>A labelled row: name on the left, control(s) on the right.</summary>
        public static RectTransform Row(Transform parent, string label, float labelWidth = 230)
        {
            var row = HStack(parent, "Row " + label, 14);
            Size(row, h: 56);
            var t = Text(row, label, 22, Mute, false, TextAlignmentOptions.MidlineLeft);
            Size(t, labelWidth, 56);
            return row;
        }

        public static RectTransform Panel(Transform parent, string name, Color color, int pad = 20, float spacing = 12)
        {
            var rt = VStack(parent, name, spacing, pad);
            Fill(rt, color);
            return rt;
        }

        public static Image Dot(Transform parent, Color c, float size = 18)
        {
            var rt = Box(parent, "Dot");
            Size(rt, size, size);
            return Fill(rt, c);
        }
    }
}
