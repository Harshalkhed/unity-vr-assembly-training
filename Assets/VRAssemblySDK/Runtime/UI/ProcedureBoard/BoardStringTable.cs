using UnityEngine;

namespace VRAssemblySDK.UI.ProcedureBoard
{
    /// <summary>
    /// Every hard-coded chrome string the Procedure Board, spatial part labels, and the assembly-complete
    /// visualizer show the learner — centralised so a project can author one asset per language instead of
    /// editing code (UNIVERSALITY_EVALUATION.md #8). Threaded through <c>Bind</c>/<c>Refresh</c>/<c>Build</c>
    /// calls exactly like <see cref="ProcedureBoardStyleSettings"/> is for colour.
    ///
    /// Learner-authored CONTENT (step instructions, hazards, hints, SOP text) already comes from data, not code,
    /// and is untouched by this — this covers only the surrounding UI chrome: headers, button labels, badges.
    /// Defaults match the English strings that were hard-coded before this existed, so a board with no table
    /// assigned renders byte-identical to before.
    /// </summary>
    [CreateAssetMenu(fileName = "BoardStrings", menuName = "VR Assembly SDK/UI/Board String Table", order = 41)]
    public class BoardStringTable : ScriptableObject
    {
        [Header("Board header")]
        public string boardTitle = "PROCEDURE BOARD";
        public string emptyStateMessage = "No procedure steps authored for this assembly.";

        [Header("Step detail panel")]
        [Tooltip("Shown before the list of target part names, e.g. \"TARGET  Bolt, Cover\".")]
        public string targetPrefix = "TARGET  ";
        public string safetyNoteHeader = "SAFETY NOTE";
        public string toolsRequiredHeader = "TOOLS REQUIRED";
        public string hintHeader = "HINT";
        public string remediationHeader = "BEFORE YOU RETRY";
        public string viewMoreDetailsButton = "VIEW MORE DETAILS";
        public string hideDetailsButton = "HIDE DETAILS";

        [Header("Action bar")]
        public string detailsButton = "DETAILS";
        public string noHintButton = "NO HINT";
        public string hideHintButton = "HIDE HINT";
        public string resetButton = "RESET";
        public string confirmResetButton = "CONFIRM RESET?";
        [Tooltip("Shown on the reset button instead of RESET when RemediationPolicy.maxAttempts has been reached.")]
        public string retryExhaustedButton = "ATTEMPTS EXHAUSTED";
        [Tooltip("Shown on the reset button instead of RESET when RemediationPolicy.requireRemediationBeforeRetry " +
                 "is blocking retry. Pressing it acknowledges the guidance below, then the button reverts to RESET.")]
        public string acknowledgeRemediationButton = "REVIEW & RETRY";

        [Header("Assembly complete")]
        public string assemblyCompleteMessage = "Assembly Complete!";
        public string doneMessage = "Done";

        [Header("Step tile badges")]
        public string stepActiveBadge = "ACTIVE";
        public string stepDoneBadge = "DONE";
        public string stepNextBadge = "NEXT";
        public string stepErrorBadge = "ERROR";
        public string stepLockedBadge = "LOCKED";

        [Header("Part label badges")]
        public string labelCurrentBadge = "CURRENT";
        public string labelAvailableBadge = "AVAILABLE";
        public string labelReadyBadge = "READY";
        public string labelDoneBadge = "DONE";
        public string labelErrorBadge = "ERROR";
        public string labelLockedBadge = "LOCKED";

        public string Badge(ProcedureStepState s)
        {
            switch (s)
            {
                case ProcedureStepState.Active:    return stepActiveBadge;
                case ProcedureStepState.Completed: return stepDoneBadge;
                case ProcedureStepState.Available: return stepNextBadge;
                case ProcedureStepState.Blocked:   return stepErrorBadge;
                default:                           return stepLockedBadge;
            }
        }

        public string Badge(PartLabelState s)
        {
            switch (s)
            {
                case PartLabelState.Current:   return labelCurrentBadge;
                case PartLabelState.Available: return labelAvailableBadge;
                case PartLabelState.Ready:     return labelReadyBadge;
                case PartLabelState.Completed: return labelDoneBadge;
                case PartLabelState.Error:     return labelErrorBadge;
                default:                       return labelLockedBadge;
            }
        }

        // ── Runtime default (used when no asset is assigned) ──────────────

        private static BoardStringTable _default;

        /// <summary>Returns <paramref name="table"/>, or a shared default instance when null.</summary>
        public static BoardStringTable Resolve(BoardStringTable table)
        {
            if (table != null) return table;
            if (_default == null)
            {
                _default = CreateInstance<BoardStringTable>();
                _default.name      = "[SDK] DefaultBoardStringTable";
                _default.hideFlags = HideFlags.HideAndDontSave;
            }
            return _default;
        }
    }
}
