using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace VRAssemblySDK.UI.ProcedureBoard
{
    /// <summary>
    /// Builds the board's native uGUI hierarchy (no PNG background) and wires the
    /// component references. One code path serves runtime auto-build and the
    /// Editor menu that saves a prefab, so both always match.
    ///
    /// Layout (1600 x 900 reference px; see spec "Board Layout"):
    ///   header + progress        top 140 px
    ///   tile list | detail       left / right halves
    ///   DETAILS  HINT  RESET     bottom action bar
    /// Sizes assume the default 1.3 m board width: 0.8125 mm per px, so 26 px
    /// body text is ~2.1 cm and the 118 px tile ~9.6 cm (spec minimums 1.8 cm / 7.5 cm).
    /// </summary>
    public static class ProcedureBoardBuilder
    {
        public const float ReferenceWidth  = 1600f;
        public const float ReferenceHeight = 900f;
        private const float TileHeight = 118f;

        private static int S(ProcedureBoardStyleSettings st, int px) => Mathf.RoundToInt(px * st.textScale);

        // ── Editor hooks: bake the rounded corner into a real sprite asset ─
        // so a hierarchy built in the Editor serialises into the scene.

        /// <summary>Readable rounded-rect texture for the Editor to save as a PNG sprite.</summary>
        public static Texture2D CreateRoundedTexture() => ProcedureUI.CreateRoundedTexture();

        /// <summary>9-slice border (px) matching <see cref="CreateRoundedTexture"/>.</summary>
        public static int RoundedBorderPixels => ProcedureUI.RoundedRadius;

        /// <summary>Uses a saved sprite for every rounded panel until cleared with null.</summary>
        public static void SetRoundedSpriteOverride(Sprite sprite) => ProcedureUI.RoundedOverride = sprite;

        /// <summary>Creates the canvas hierarchy under <paramref name="controller"/> and wires it in.</summary>
        internal static void Build(ProcedureBoardController controller, ProcedureBoardStyleSettings style, BoardStringTable strings = null)
        {
            style = ProcedureBoardStyleSettings.Resolve(style);
            strings = BoardStringTable.Resolve(strings);

            // ── Canvas shell ───────────────────────────────────────────────
            var canvasGO = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas),
                                          typeof(CanvasGroup), typeof(GraphicRaycaster), typeof(Image));
            canvasGO.transform.SetParent(controller.transform, false);
            canvasGO.AddComponent<TrackedDeviceGraphicRaycaster>();   // XRI ray/poke input

            var canvas = canvasGO.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;

            var canvasRect = (RectTransform)canvasGO.transform;
            canvasRect.sizeDelta  = new Vector2(ReferenceWidth, ReferenceHeight);
            canvasRect.localScale = Vector3.one * (controller.BoardWidthMetres / ReferenceWidth);

            var border = canvasGO.GetComponent<Image>();
            border.sprite = ProcedureUI.Rounded; border.type = Image.Type.Sliced; border.raycastTarget = false;

            var fill = ProcedureUI.Panel("Panel", canvasRect, style.Panel);
            ProcedureUI.Stretch(fill.rectTransform, 3f);

            var view = canvasGO.AddComponent<ProcedureBoardView>();
            view._canvas = canvas;
            view._group  = canvasGO.GetComponent<CanvasGroup>();
            view._panel  = fill;
            view._panelBorder = border;

            // ── Header ─────────────────────────────────────────────────────
            view._title = ProcedureUI.Label("Title", fill.rectTransform, S(style, 46), style.textPrimary,
                                            FontStyle.Bold, TextAnchor.MiddleLeft, strings.boardTitle);
            ProcedureUI.Anchor(view._title.rectTransform, new Vector2(0, 1), new Vector2(0.62f, 1),
                               new Vector2(44, -100), new Vector2(0, -20));
            view._counter = ProcedureUI.Label("Counter", fill.rectTransform, S(style, 34), style.TextSecondary,
                                              FontStyle.Bold, TextAnchor.MiddleRight);
            ProcedureUI.Anchor(view._counter.rectTransform, new Vector2(0.62f, 1), new Vector2(1, 1),
                               new Vector2(0, -100), new Vector2(-44, -20));

            view._progressTrack = ProcedureUI.Panel("ProgressTrack", fill.rectTransform, style.PanelRaised);
            ProcedureUI.Anchor(view._progressTrack.rectTransform, new Vector2(0, 1), new Vector2(1, 1),
                               new Vector2(44, -122), new Vector2(-44, -106));
            view._progressDone    = ProcedureUI.Panel("ProgressDone",    view._progressTrack.rectTransform, style.success);
            view._progressCurrent = ProcedureUI.Panel("ProgressCurrent", view._progressTrack.rectTransform, style.warningAmber);

            // ── Body (collapsible) ─────────────────────────────────────────
            var body = ProcedureUI.Rect("Body", fill.rectTransform);
            ProcedureUI.Anchor(body, Vector2.zero, Vector2.one, Vector2.zero, new Vector2(0, -140));
            view._body = body.gameObject;

            var tileList = BuildTileList(body, style, strings);
            var detail   = BuildDetail(body, style);
            var actions  = BuildActionBar(body, style);

            controller._view     = view;
            controller._tileList = tileList;
            controller._detail   = detail;
            controller._actions  = actions;
        }

        // ── Tile list ─────────────────────────────────────────────────────

        private static ProcedureTileList BuildTileList(RectTransform parent, ProcedureBoardStyleSettings st, BoardStringTable strings)
        {
            var root = ProcedureUI.Rect("TileList", parent);
            ProcedureUI.Anchor(root, new Vector2(0, 0), new Vector2(0.5f, 1),
                               new Vector2(30, 124), new Vector2(-10, 0));
            var list = root.gameObject.AddComponent<ProcedureTileList>();

            var content = ProcedureUI.VerticalScroll("Scroll", root, out var scroll);
            ProcedureUI.Stretch((RectTransform)scroll.transform);
            ProcedureUI.VerticalLayout(content.gameObject, 10f, new RectOffset(0, 0, 4, 4));

            list._content = content;
            list._scroll  = scroll;

            var empty = ProcedureUI.Label("EmptyState", root, S(st, 28), st.TextSecondary, FontStyle.Italic,
                                          TextAnchor.MiddleCenter, strings.emptyStateMessage);
            ProcedureUI.Stretch(empty.rectTransform, 20f);
            list._emptyState = empty.gameObject;
            empty.gameObject.SetActive(false);

            list._tileTemplate = BuildTileTemplate(root, st);
            return list;
        }

        /// <summary>Wraps within the rect and shrinks between the sizes; overflow beyond that is clipped, never spilled.</summary>
        private static void FitToBox(Text t, int minSize, int maxSize)
        {
            t.horizontalOverflow  = HorizontalWrapMode.Wrap;
            t.verticalOverflow    = VerticalWrapMode.Truncate;
            t.resizeTextForBestFit = true;
            t.resizeTextMinSize   = minSize;
            t.resizeTextMaxSize   = maxSize;
        }

        private static ProcedureTileView BuildTileTemplate(RectTransform parent, ProcedureBoardStyleSettings st)
        {
            var frame = ProcedureUI.Panel("TileTemplate", parent, st.Border, raycast: true);
            var tile  = frame.gameObject.AddComponent<ProcedureTileView>();
            var le = frame.gameObject.AddComponent<LayoutElement>();
            le.minHeight = le.preferredHeight = TileHeight;

            var button = frame.gameObject.AddComponent<Button>();
            button.targetGraphic = frame;
            var colors = button.colors;
            colors.highlightedColor = new Color(0.82f, 0.95f, 1f, 1f);
            colors.pressedColor     = new Color(0.6f, 0.8f, 0.9f, 1f);
            button.colors = colors;

            var bg = ProcedureUI.Panel("Background", frame.rectTransform, st.Panel);
            ProcedureUI.Stretch(bg.rectTransform, 3f);

            var bar = ProcedureUI.Panel("AccentBar", bg.rectTransform, st.focusCyan, rounded: false);
            ProcedureUI.Anchor(bar.rectTransform, new Vector2(0, 0), new Vector2(0, 1),
                               new Vector2(0, 14), new Vector2(8, -14));

            var number = ProcedureUI.Label("Number", bg.rectTransform, S(st, 36), st.TextSecondary, FontStyle.Bold);
            ProcedureUI.Anchor(number.rectTransform, new Vector2(0, 0), new Vector2(0, 1),
                               new Vector2(28, 0), new Vector2(102, 0));

            var title = ProcedureUI.Label("Title", bg.rectTransform, S(st, 30), st.textPrimary, FontStyle.Bold);
            ProcedureUI.Anchor(title.rectTransform, new Vector2(0, 0.46f), new Vector2(1, 1),
                               new Vector2(104, 0), new Vector2(-170, -10));
            // Long titles shrink (then wrap and clip) inside their own box, which ends before the
            // status badge — never run underneath it.
            FitToBox(title, S(st, 18), S(st, 30));

            var preview = ProcedureUI.Label("Preview", bg.rectTransform, S(st, 24), st.TextSecondary);
            ProcedureUI.Anchor(preview.rectTransform, new Vector2(0, 0), new Vector2(1, 0.5f),
                               new Vector2(104, 8), new Vector2(-70, 0));
            FitToBox(preview, S(st, 16), S(st, 24));

            var badgeBg = ProcedureUI.Panel("BadgeBg", bg.rectTransform, st.blocked);
            ProcedureUI.Anchor(badgeBg.rectTransform, new Vector2(1, 1), new Vector2(1, 1),
                               new Vector2(-150, -46), new Vector2(-16, -12));
            var badge = ProcedureUI.Label("Badge", badgeBg.rectTransform, S(st, 20), st.Panel,
                                          FontStyle.Bold, TextAnchor.MiddleCenter);
            ProcedureUI.Stretch(badge.rectTransform);

            var icon = ProcedureUI.Panel("Icon", bg.rectTransform, Color.white, rounded: false);
            ProcedureUI.Anchor(icon.rectTransform, new Vector2(1, 0), new Vector2(1, 0),
                               new Vector2(-60, 12), new Vector2(-16, 56));
            icon.preserveAspect = true;
            icon.enabled = false;

            tile._frame = frame; tile._background = bg; tile._accentBar = bar; tile._icon = icon;
            tile._number = number; tile._title = title; tile._preview = preview;
            tile._badgeBackground = badgeBg; tile._badge = badge; tile._button = button;

            frame.gameObject.SetActive(false);   // template only; clones are activated by the list
            return tile;
        }

        // ── Detail panel ──────────────────────────────────────────────────

        private static ProcedureStepDetailView BuildDetail(RectTransform parent, ProcedureBoardStyleSettings st)
        {
            var rootImg = ProcedureUI.Panel("StepDetail", parent, st.PanelRaised);
            ProcedureUI.Anchor(rootImg.rectTransform, new Vector2(0.5f, 0), Vector2.one,
                               new Vector2(10, 124), new Vector2(-30, 0));
            var view = rootImg.gameObject.AddComponent<ProcedureStepDetailView>();

            var content = ProcedureUI.VerticalScroll("Scroll", rootImg.rectTransform, out var scroll);
            ProcedureUI.Stretch((RectTransform)scroll.transform, 6f);
            ProcedureUI.VerticalLayout(content.gameObject, 14f, new RectOffset(24, 24, 20, 20));
            view._content = scroll.gameObject;

            view._title = ProcedureUI.Label("Title", content, S(st, 40), st.textPrimary, FontStyle.Bold);
            view._instruction = ProcedureUI.Label("Instruction", content, S(st, 28), st.textPrimary);

            var media = ProcedureUI.Panel("Media", content, Color.white, rounded: false);
            media.gameObject.AddComponent<LayoutElement>().preferredHeight = 220f;
            view._media = media;

            view._targetText = ProcedureUI.Label("Target", content, S(st, 24), st.focusCyan, FontStyle.Bold);
            view._targetRow  = view._targetText.gameObject;

            BuildCard(content, "Safety", st, out view._safetyPanel, out view._safetyAccent,
                      out view._safetyHeader, out view._safetyText);
            BuildCard(content, "Tools", st, out view._toolsPanel, out _,
                      out view._toolsHeader, out view._toolsText);
            BuildCard(content, "Hint", st, out view._hintPanel, out _,
                      out view._hintHeader, out view._hintText);
            BuildCard(content, "Remediation", st, out view._remediationPanel, out view._remediationAccent,
                      out view._remediationHeader, out view._remediationText);

            var more = ProcedureUI.Panel("MoreButton", content, st.Border, raycast: true);
            more.gameObject.AddComponent<LayoutElement>().preferredHeight = 60f;
            var moreFill = ProcedureUI.Panel("Fill", more.rectTransform, st.Panel);
            ProcedureUI.Stretch(moreFill.rectTransform, 2f);
            view._moreButton = more.gameObject.AddComponent<Button>();
            view._moreButton.targetGraphic = more;
            view._moreButtonLabel = ProcedureUI.Label("Label", more.rectTransform, S(st, 24), st.textPrimary,
                                                      FontStyle.Bold, TextAnchor.MiddleCenter, "VIEW MORE DETAILS");
            ProcedureUI.Stretch(view._moreButtonLabel.rectTransform);

            view._moreDetailsText  = ProcedureUI.Label("MoreDetails", content, S(st, 26), st.textPrimary);
            view._moreDetailsPanel = view._moreDetailsText.gameObject;

            var empty = ProcedureUI.Label("EmptyState", rootImg.rectTransform, S(st, 28), st.TextSecondary,
                                          FontStyle.Italic, TextAnchor.MiddleCenter, "No step selected.");
            ProcedureUI.Stretch(empty.rectTransform, 20f);
            view._emptyState = empty.gameObject;

            // Optional rows start hidden; Bind toggles them.
            foreach (var go in new[] { media.gameObject, view._targetRow, view._safetyPanel, view._toolsPanel,
                                       view._hintPanel, view._remediationPanel, view._moreDetailsPanel, view._moreButton.gameObject })
                go.SetActive(false);
            return view;
        }

        private static void BuildCard(RectTransform parent, string name, ProcedureBoardStyleSettings st,
                                      out GameObject root, out Image accent, out Text header, out Text body)
        {
            var card = ProcedureUI.Panel(name, parent, st.Panel);
            ProcedureUI.VerticalLayout(card.gameObject, 4f, new RectOffset(28, 16, 12, 12));
            root = card.gameObject;

            accent = ProcedureUI.Panel("Accent", card.rectTransform, st.focusCyan, rounded: false);
            ProcedureUI.Anchor(accent.rectTransform, new Vector2(0, 0), new Vector2(0, 1),
                               new Vector2(0, 8), new Vector2(8, -8));
            accent.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;

            header = ProcedureUI.Label("Header", card.rectTransform, S(st, 22), st.focusCyan, FontStyle.Bold);
            body   = ProcedureUI.Label("Body",   card.rectTransform, S(st, 26), st.textPrimary);
        }

        // ── Action bar ────────────────────────────────────────────────────

        private static ProcedureBoardActionBar BuildActionBar(RectTransform parent, ProcedureBoardStyleSettings st)
        {
            var root = ProcedureUI.Rect("ActionBar", parent);
            ProcedureUI.Anchor(root, new Vector2(0, 0), new Vector2(1, 0),
                               new Vector2(30, 24), new Vector2(-30, 104));
            var h = root.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 20f; h.childControlWidth = h.childControlHeight = true;
            h.childForceExpandWidth = h.childForceExpandHeight = true;

            var bar = root.gameObject.AddComponent<ProcedureBoardActionBar>();
            BuildActionButton(root, "Details", st, out bar._detailsButton, out bar._detailsLabel, out bar._detailsFrame, "DETAILS");
            BuildActionButton(root, "Hint",    st, out bar._hintButton,    out bar._hintLabel,    out bar._hintFrame,    "HINT");
            BuildActionButton(root, "Reset",   st, out bar._resetButton,   out bar._resetLabel,   out bar._resetFrame,   "RESET");
            return bar;
        }

        private static void BuildActionButton(RectTransform parent, string name, ProcedureBoardStyleSettings st,
                                              out Button button, out Text label, out Image frame, string text)
        {
            frame = ProcedureUI.Panel(name, parent, st.Border, raycast: true);
            button = frame.gameObject.AddComponent<Button>();
            button.targetGraphic = frame;
            var colors = button.colors;
            colors.highlightedColor = new Color(0.82f, 0.95f, 1f, 1f);
            colors.pressedColor     = new Color(0.6f, 0.8f, 0.9f, 1f);
            button.colors = colors;

            var fill = ProcedureUI.Panel("Fill", frame.rectTransform, st.Panel);
            ProcedureUI.Stretch(fill.rectTransform, 3f);
            label = ProcedureUI.Label("Label", frame.rectTransform, S(st, 30), st.textPrimary,
                                      FontStyle.Bold, TextAnchor.MiddleCenter, text);
            ProcedureUI.Stretch(label.rectTransform);
        }
    }
}
