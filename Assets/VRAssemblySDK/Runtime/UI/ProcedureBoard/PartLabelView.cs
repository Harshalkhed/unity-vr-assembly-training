using UnityEngine;
using UnityEngine.UI;

namespace VRAssemblySDK.UI.ProcedureBoard
{
    /// <summary>
    /// Spatial part tag (PHASE1_PROCEDURE_BOARD_UI_SPEC.md "Improved 3D Part
    /// Labels"): dark translucent rounded panel, white part name, muted-blue ID,
    /// status dot + text badge, cyan leader line. Presentation only — it binds a
    /// <see cref="PartLabelViewModel"/> and is positioned by its owner
    /// (<see cref="Visuals.Labels.PartLabelSystem"/>).
    ///
    /// Authored at 1000 px/m like the previous label so text sizing stays easy
    /// to reason about: name 30 px = 3 cm, ID 20 px = 2 cm.
    /// </summary>
    public class PartLabelView
    {
        public const float PixelsPerMetre = 1000f;
        private const float HeightPx = 104f;
        private const float BorderPx = 2f;
        private const float MinWidthPx = 320f;

        private static Material _lineMaterial;

        public GameObject    Root  { get; private set; }
        public RectTransform Panel { get; private set; }

        private LineRenderer _line;
        private Image _frame, _fillImage, _dot, _badgeBg;
        private Text  _name, _code, _badge;

        public string NameText   => _name.text;
        public string CodeText   => _code.text;
        public string StatusText => _badge.text;
        public Color  LineColor  => _line.startColor;
        public Color  DotColor   => _dot.color;

        /// <param name="widthMetres">Panel width; height follows a fixed aspect.</param>
        public static PartLabelView Create(Transform parent, float widthMetres, float lineWidthMetres)
        {
            var v = new PartLabelView();
            // Floor at the width the two-row layout needs (name + badge + ID) so an old
            // serialized narrow width can never make the badge overlap the ID.
            float widthPx = Mathf.Max(MinWidthPx, widthMetres * PixelsPerMetre);

            var root = new GameObject("[SDK] PartLabel");
            root.transform.SetParent(parent, false);
            v.Root = root;

            // Leader line (world space, cyan — colour set in Bind)
            v._line = root.AddComponent<LineRenderer>();
            v._line.useWorldSpace = true;
            v._line.positionCount = 2;
            v._line.startWidth = v._line.endWidth = lineWidthMetres;
            v._line.material = LineMaterial();
            v._line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            v._line.receiveShadows = false;

            // World-space canvas panel; the Image on this GO is the border frame.
            var panelGO = new GameObject("Panel", typeof(RectTransform), typeof(Canvas));
            panelGO.transform.SetParent(root.transform, false);
            panelGO.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;

            v.Panel = (RectTransform)panelGO.transform;
            v.Panel.sizeDelta  = new Vector2(widthPx, HeightPx);
            v.Panel.localScale = Vector3.one / PixelsPerMetre;
            v.Panel.pivot      = new Vector2(0f, 0.5f);   // left edge is the anchor; grows away from the line

            v._frame = panelGO.AddComponent<Image>();
            v._frame.sprite = ProcedureUI.Rounded; v._frame.type = Image.Type.Sliced;
            v._frame.raycastTarget = false;

            var fill = ProcedureUI.Panel("Fill", v.Panel, Color.white);   // colour set in Bind
            ProcedureUI.Stretch(fill.rectTransform, BorderPx);
            v._fillImage = fill;

            // Row 1: status dot + name
            v._dot = ProcedureUI.Panel("Dot", v.Panel, Color.white);
            ProcedureUI.Anchor(v._dot.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                               new Vector2(18f, -46f), new Vector2(40f, -24f));
            v._name = ProcedureUI.Label("Name", v.Panel, 30, Color.white, FontStyle.Bold);
            ProcedureUI.Anchor(v._name.rectTransform, new Vector2(0f, 0.5f), new Vector2(1f, 1f),
                               new Vector2(52f, 0f), new Vector2(-14f, -8f));
            v._name.horizontalOverflow = HorizontalWrapMode.Overflow;

            // Row 2: ID (left) + status badge (right)
            v._code = ProcedureUI.Label("Code", v.Panel, 20, Color.white);
            // ID column ends before the badge (badge is 124 px + 14 px margin from the right).
            ProcedureUI.Anchor(v._code.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0.5f),
                               new Vector2(52f, 8f), new Vector2(-152f, 0f));

            v._badgeBg = ProcedureUI.Panel("BadgeBg", v.Panel, Color.white);
            ProcedureUI.Anchor(v._badgeBg.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 0f),
                               new Vector2(-138f, 12f), new Vector2(-14f, 42f));
            v._badge = ProcedureUI.Label("Badge", v._badgeBg.rectTransform, 18, Color.black,
                                         FontStyle.Bold, TextAnchor.MiddleCenter);
            ProcedureUI.Stretch(v._badge.rectTransform);

            return v;
        }

        public void Bind(PartLabelViewModel vm, ProcedureBoardStyleSettings style, bool showCode)
        {
            style = ProcedureBoardStyleSettings.Resolve(style);
            Color accent = style.Accent(vm.State);

            _name.text = vm.DisplayName;
            _name.color = style.textPrimary;

            _code.text = showCode ? vm.PartID : string.Empty;
            _code.color = style.TextSecondary;

            _badge.text  = vm.StatusText;
            var badgeText = style.Panel; badgeText.a = 1f;   // opaque so it stays crisp on the accent fill
            _badge.color = badgeText;
            _badgeBg.color = accent;
            _dot.color   = accent;

            _fillImage.color = style.Panel;
            var edge = vm.State == PartLabelState.Error ? style.error : style.Border;
            _frame.color = edge;

            // Leader stays cyan across states (spec) — status is carried by dot + badge text.
            _line.startColor = _line.endColor = style.focusCyan;
        }

        public void SetActive(bool active) { if (Root.activeSelf != active) Root.SetActive(active); }

        /// <summary>Positions the tag and its leader line for this frame.</summary>
        public void Place(Vector3 anchor, Quaternion rotation, Vector3 lineStart, float scaleFactor, float lineWidth)
        {
            Root.transform.position = anchor;
            Panel.SetPositionAndRotation(anchor, rotation);
            Panel.localScale = Vector3.one * (scaleFactor / PixelsPerMetre);

            _line.startWidth = _line.endWidth = lineWidth * scaleFactor;
            _line.SetPosition(0, lineStart);
            _line.SetPosition(1, anchor);
        }

        private static Material LineMaterial()
        {
            if (_lineMaterial != null) return _lineMaterial;
            var shader = Shader.Find("Sprites/Default");   // vertex-colour unlit
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Unlit");
            _lineMaterial = new Material(shader) { name = "[SDK] LabelLine", hideFlags = HideFlags.HideAndDontSave };
            return _lineMaterial;
        }
    }
}
