using UnityEngine;
using UnityEngine.UI;

namespace VRAssemblySDK.UI.ProcedureBoard
{
    /// <summary>
    /// Small helpers for building native uGUI hierarchies in code. Used by
    /// <see cref="ProcedureBoardBuilder"/> and <see cref="PartLabelView"/> so the
    /// board works with zero prefab wiring and the same code path produces the
    /// prefab saved by the Editor menu.
    /// </summary>
    internal static class ProcedureUI
    {
        private static Font   _font;
        private static Sprite _rounded;

        /// <summary>Editor-baked sprite asset used instead of the generated one, so built hierarchies serialise.</summary>
        internal static Sprite RoundedOverride;

        public static Font Font
        {
            get
            {
                if (_font != null) return _font;
                // GetBuiltinResource throws on unknown names; the name changed across versions.
                try { _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); } catch { }
                if (_font == null)
                    try { _font = Resources.GetBuiltinResource<Font>("Arial.ttf"); } catch { }
                return _font;
            }
        }

        /// <summary>9-sliceable rounded rectangle, generated once (no texture asset needed).</summary>
        public static Sprite Rounded
        {
            get
            {
                if (RoundedOverride != null) return RoundedOverride;
                if (_rounded != null) return _rounded;

                var tex = CreateRoundedTexture();
                tex.hideFlags = HideFlags.HideAndDontSave;
                _rounded = Sprite.Create(tex, new Rect(0, 0, RoundedSize, RoundedSize), new Vector2(0.5f, 0.5f),
                                         100f, 0, SpriteMeshType.FullRect,
                                         new Vector4(RoundedRadius, RoundedRadius, RoundedRadius, RoundedRadius));
                _rounded.name      = "[SDK] RoundedRect";
                _rounded.hideFlags = HideFlags.HideAndDontSave;
                return _rounded;
            }
        }

        internal const int RoundedSize = 64, RoundedRadius = 20;

        /// <summary>Rounded-rect alpha texture (readable, so the Editor can encode it to PNG).</summary>
        internal static Texture2D CreateRoundedTexture()
        {
            const int size = RoundedSize, radius = RoundedRadius;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "[SDK] RoundedRect", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
            };
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = Mathf.Max(radius - x - 0.5f, x + 0.5f - (size - radius), 0f);
                float dy = Mathf.Max(radius - y - 0.5f, y + 0.5f - (size - radius), 0f);
                float a  = Mathf.Clamp01(radius - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f);
                px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            return tex;
        }

        public static RectTransform Rect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        /// <summary>Anchors a rect to a fraction of its parent plus pixel insets.</summary>
        public static RectTransform Anchor(RectTransform r, Vector2 min, Vector2 max,
                                           Vector2 offsetMin = default, Vector2 offsetMax = default)
        {
            r.anchorMin = min; r.anchorMax = max;
            r.offsetMin = offsetMin; r.offsetMax = offsetMax;
            return r;
        }

        public static RectTransform Stretch(RectTransform r, float inset = 0f) =>
            Anchor(r, Vector2.zero, Vector2.one, new Vector2(inset, inset), new Vector2(-inset, -inset));

        public static Image Panel(string name, Transform parent, Color color, bool rounded = true, bool raycast = false)
        {
            var img = Rect(name, parent).gameObject.AddComponent<Image>();
            img.color         = color;
            img.raycastTarget = raycast;
            if (rounded) { img.sprite = Rounded; img.type = Image.Type.Sliced; }
            return img;
        }

        public static Text Label(string name, Transform parent, int size, Color color,
                                 FontStyle style = FontStyle.Normal,
                                 TextAnchor anchor = TextAnchor.MiddleLeft, string text = "")
        {
            var t = Rect(name, parent).gameObject.AddComponent<Text>();
            t.font               = Font;
            t.fontSize           = size;
            t.fontStyle          = style;
            t.color              = color;
            t.alignment          = anchor;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow   = VerticalWrapMode.Truncate;
            t.raycastTarget      = false;
            t.text               = text;
            return t;
        }

        public static VerticalLayoutGroup VerticalLayout(GameObject go, float spacing, RectOffset padding,
                                                         bool controlWidth = true)
        {
            var v = go.AddComponent<VerticalLayoutGroup>();
            v.spacing = spacing; v.padding = padding;
            v.childControlWidth  = controlWidth; v.childControlHeight = true;
            v.childForceExpandWidth = true;      v.childForceExpandHeight = false;
            return v;
        }

        /// <summary>Vertical ScrollRect with a clipped viewport; returns the content rect.</summary>
        public static RectTransform VerticalScroll(string name, Transform parent, out ScrollRect scroll)
        {
            var root = Rect(name, parent);
            scroll = root.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false; scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 30f;

            var viewport = Rect("Viewport", root);
            Stretch(viewport);
            viewport.gameObject.AddComponent<RectMask2D>();
            // Transparent raycast catcher so drag-scroll works on empty space.
            viewport.gameObject.AddComponent<Image>().color = Color.clear;

            var content = Rect("Content", viewport);
            content.anchorMin = new Vector2(0, 1); content.anchorMax = new Vector2(1, 1);
            content.pivot = new Vector2(0.5f, 1f); content.offsetMin = content.offsetMax = Vector2.zero;
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            scroll.viewport = viewport; scroll.content = content;
            return content;
        }

        public static void SetActiveIfChanged(GameObject go, bool active)
        {
            if (go != null && go.activeSelf != active) go.SetActive(active);
        }
    }
}
