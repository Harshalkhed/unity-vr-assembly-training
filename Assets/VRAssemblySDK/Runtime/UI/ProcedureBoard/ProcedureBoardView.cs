using UnityEngine;
using UnityEngine.UI;

namespace VRAssemblySDK.UI.ProcedureBoard
{
    /// <summary>
    /// The board shell: world-space canvas, header ("STEP 02 / 05"), overall
    /// progress bar, and show / hide / collapse with a short fade. Holds no
    /// procedure state — the controller pushes values in.
    /// </summary>
    [AddComponentMenu("VR Assembly SDK/UI/Procedure Board View")]
    public class ProcedureBoardView : MonoBehaviour
    {
        [SerializeField] internal Canvas        _canvas;
        [SerializeField] internal CanvasGroup   _group;
        [SerializeField] internal Image         _panel;
        [SerializeField] internal Image         _panelBorder;
        [SerializeField] internal Text          _title;
        [SerializeField] internal Text          _counter;
        [SerializeField] internal Image         _progressTrack;
        [SerializeField] internal Image         _progressDone;
        [SerializeField] internal Image         _progressCurrent;
        [SerializeField] internal GameObject    _body;
        [SerializeField, Min(0f)] private float _fadeSeconds = 0.15f;

        private float _targetAlpha = 1f;

        public Canvas Canvas   => _canvas;
        public bool Visible    { get; private set; } = true;
        public bool Collapsed  { get; private set; }
        public string CounterText => _counter != null ? _counter.text : string.Empty;
        public float ProgressFraction { get; private set; }

        public void ApplyStyle(ProcedureBoardStyleSettings style)
        {
            style = ProcedureBoardStyleSettings.Resolve(style);
            _panel.color        = style.Panel;
            _panelBorder.color  = style.Border;
            _title.color        = style.textPrimary;
            _counter.color      = style.TextSecondary;
            _progressTrack.color = style.PanelRaised;
            _progressDone.color  = style.success;
            _progressCurrent.color = style.warningAmber;
        }

        public void SetHeader(string boardTitle, int stepNumber, int totalSteps, bool complete, float progress)
        {
            _title.text = boardTitle;
            _counter.text = totalSteps <= 0 ? "NO STEPS"
                          : complete        ? "COMPLETE"
                                            : $"STEP {stepNumber:00} / {totalSteps:00}";

            ProgressFraction = Mathf.Clamp01(progress);
            float segment = totalSteps > 0 && !complete ? 1f / totalSteps : 0f;
            SetFill(_progressDone,    0f, ProgressFraction);
            SetFill(_progressCurrent, ProgressFraction, Mathf.Min(1f, ProgressFraction + segment));
        }

        private static void SetFill(Image fill, float from, float to)
        {
            var rt = fill.rectTransform;
            rt.anchorMin = new Vector2(from, 0f);
            rt.anchorMax = new Vector2(to,   1f);
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            fill.enabled = to > from;
        }

        // ── Visibility ─────────────────────────────────────────────────────

        public void Show()  => SetVisible(true,  animate: true);
        public void Hide()  => SetVisible(false, animate: true);
        public void Toggle() => SetVisible(!Visible, animate: true);

        /// <summary>Sets visibility, optionally without a fade (used at startup and in tests).</summary>
        public void SetVisible(bool visible, bool animate)
        {
            Visible = visible;
            _targetAlpha = visible ? 1f : 0f;

            // A hidden board must never intercept rays or block the learner's view.
            _group.interactable   = visible;
            _group.blocksRaycasts = visible;

            if (!animate || _fadeSeconds <= 0f) _group.alpha = _targetAlpha;
        }

        public void SetCollapsed(bool collapsed)
        {
            Collapsed = collapsed;
            ProcedureUI.SetActiveIfChanged(_body, !collapsed);
        }

        private void Update()
        {
            if (Mathf.Approximately(_group.alpha, _targetAlpha)) return;
            float step = _fadeSeconds > 0f ? Time.unscaledDeltaTime / _fadeSeconds : 1f;
            _group.alpha = Mathf.MoveTowards(_group.alpha, _targetAlpha, step);
        }
    }
}
