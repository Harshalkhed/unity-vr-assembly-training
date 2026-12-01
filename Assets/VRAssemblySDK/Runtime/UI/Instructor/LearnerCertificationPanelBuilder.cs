using UnityEngine;
using UnityEngine.UI;
using VRAssemblySDK.UI.ProcedureBoard;

namespace VRAssemblySDK.UI.Instructor
{
    /// <summary>
    /// Builds the Learner Certification panel from code when no view is assigned (zero-wiring, same ethos as
    /// <see cref="ProcedureBoardBuilder"/>) — a small screen-space overlay card for an instructor/observer
    /// surface (desktop), not a world-space board a learner would see.
    /// </summary>
    internal static class LearnerCertificationPanelBuilder
    {
        public static void Build(LearnerCertificationPanel panel, ProcedureBoardStyleSettings style)
        {
            var st = ProcedureBoardStyleSettings.Resolve(style);

            var canvasGO = new GameObject("LearnerCertificationCanvas");
            canvasGO.transform.SetParent(panel.transform, false);
            var canvas = canvasGO.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvasGO.AddComponent<CanvasScaler>().uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            canvasGO.AddComponent<GraphicRaycaster>();

            var root = ProcedureUI.Panel("Card", canvasGO.transform, st.PanelRaised);
            ProcedureUI.Anchor(root.rectTransform, new Vector2(1, 1), new Vector2(1, 1),
                               new Vector2(-340, -260), new Vector2(-20, -20));

            var view = root.gameObject.AddComponent<LearnerCertificationView>();

            // Content and the empty state are separate, mutually-exclusive siblings under root — same pattern
            // as ProcedureStepDetailView's _content/_emptyState — so toggling one never touches the other.
            var content = ProcedureUI.Rect("Content", root.rectTransform);
            ProcedureUI.Stretch(content, 4f);
            ProcedureUI.VerticalLayout(content.gameObject, 8f, new RectOffset(20, 20, 16, 16));
            view._content = content.gameObject;

            view._header = ProcedureUI.Label("Header", content, 24, st.textPrimary, FontStyle.Bold);

            var badgeRow = ProcedureUI.Rect("BadgeRow", content);
            badgeRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 36f;
            var badge = ProcedureUI.Panel("Badge", badgeRow, st.blocked, rounded: true);
            ProcedureUI.Anchor(badge.rectTransform, new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(0, -16), new Vector2(160, 16));
            view._badgeBackground = badge;
            view._badgeText = ProcedureUI.Label("BadgeText", badge.rectTransform, 20, Color.black, FontStyle.Bold, TextAnchor.MiddleCenter);
            ProcedureUI.Stretch(view._badgeText.rectTransform);

            view._attemptsText = ProcedureUI.Label("Attempts", content, 20, st.textPrimary);
            view._certifiedText = ProcedureUI.Label("Certified", content, 18, st.TextSecondary);
            view._expiresText = ProcedureUI.Label("Expires", content, 18, st.TextSecondary);
            view._signOffText = ProcedureUI.Label("SignOff", content, 18, st.TextSecondary);

            var empty = ProcedureUI.Label("EmptyState", root.rectTransform, 20, st.TextSecondary, FontStyle.Italic,
                                          TextAnchor.MiddleCenter, "No learner/assembly resolved.");
            ProcedureUI.Stretch(empty.rectTransform, 16f);
            view._emptyStateText = empty;
            view._emptyState = empty.gameObject;

            view._emptyState.SetActive(false);
            panel.GetType().GetField("_view", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                 .SetValue(panel, view);
        }
    }
}
