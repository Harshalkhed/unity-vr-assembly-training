using UnityEngine;

namespace VRAssemblySDK.UI.ProcedureBoard
{
    /// <summary>
    /// Shared design tokens for the Procedure Board and spatial part labels
    /// (PHASE1_PROCEDURE_BOARD_UI_SPEC.md "Visual Language"). One asset styles
    /// every board/label so semantic status colours stay identical across surfaces.
    ///
    /// Colour is never the only state cue: every state also has a text badge
    /// (see <see cref="ProcedureText"/>). High contrast keeps the same semantic
    /// hues but widens luminance separation.
    /// </summary>
    [CreateAssetMenu(
        fileName = "ProcedureBoardStyle",
        menuName  = "VR Assembly SDK/UI/Procedure Board Style",
        order     = 40)]
    public class ProcedureBoardStyleSettings : ScriptableObject
    {
        [Header("Surfaces")]
        public Color panel        = Hex(0x101820, 0.92f);
        public Color panelRaised  = Hex(0x172633, 0.94f);
        public Color border       = Hex(0x4FD1E5, 0.35f);

        [Header("Text")]
        public Color textPrimary   = Hex(0xF4F7FA);
        public Color textSecondary = Hex(0x9AA8B5);

        [Header("Semantic")]
        public Color focusCyan     = Hex(0x4FD1E5);
        public Color warningAmber  = Hex(0xF5B84B);
        public Color success       = Hex(0x58D68D);
        public Color error         = Hex(0xF27C7C);
        public Color blocked       = Hex(0x5F7080);

        [Header("Accessibility")]
        [Tooltip("Stronger luminance separation, opaque panels. Same semantic hues.")]
        public bool highContrast;

        [Tooltip("Multiplies board text sizes (accessibility text scaling).")]
        [Range(0.8f, 1.6f)] public float textScale = 1f;

        // ── Resolved values (high-contrast aware) ─────────────────────────

        public Color Panel       => highContrast ? Hex(0x05090D, 1f) : panel;
        public Color PanelRaised => highContrast ? Hex(0x0E1822, 1f) : panelRaised;
        public Color Border      => highContrast ? focusCyan          : border;
        public Color TextSecondary => highContrast ? Hex(0xD3DCE4)    : textSecondary;

        public Color Accent(ProcedureStepState state)
        {
            switch (state)
            {
                case ProcedureStepState.Active:      return focusCyan;
                case ProcedureStepState.Completed:   return success;
                case ProcedureStepState.Available:   return textSecondary;
                case ProcedureStepState.Blocked:     return error;
                default:                             return blocked;
            }
        }

        public Color Accent(PartLabelState state)
        {
            switch (state)
            {
                case PartLabelState.Current:   return warningAmber;
                case PartLabelState.Available: return focusCyan;
                case PartLabelState.Ready:     return success;
                case PartLabelState.Completed: return success;
                case PartLabelState.Error:     return error;
                default:                       return blocked;
            }
        }

        // ── Runtime default (used when no asset is assigned) ──────────────

        private static ProcedureBoardStyleSettings _default;

        /// <summary>Returns <paramref name="style"/>, or a shared default instance when null.</summary>
        public static ProcedureBoardStyleSettings Resolve(ProcedureBoardStyleSettings style)
        {
            if (style != null) return style;
            if (_default == null)
            {
                _default = CreateInstance<ProcedureBoardStyleSettings>();
                _default.name      = "[SDK] DefaultProcedureBoardStyle";
                _default.hideFlags = HideFlags.HideAndDontSave;
            }
            return _default;
        }

        private static Color Hex(int rgb, float a = 1f) =>
            new Color(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, a);
    }
}
