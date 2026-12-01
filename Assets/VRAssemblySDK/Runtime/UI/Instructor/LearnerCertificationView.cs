using UnityEngine;
using UnityEngine.UI;
using VRAssemblySDK.Attempts;
using VRAssemblySDK.UI.ProcedureBoard;

namespace VRAssemblySDK.UI.Instructor
{
    /// <summary>
    /// Pure presentation for one learner's certification status on one assembly (PRD 6.5/6.6). Status is shown
    /// with a text badge AND a colour accent — never colour alone (CLAUDE.md). Reuses
    /// <see cref="ProcedureBoardStyleSettings"/>'s semantic tokens so this reads as the same visual language as
    /// the Procedure Board, just on the instructor-facing surface instead of the learner-facing one.
    /// </summary>
    [AddComponentMenu("VR Assembly SDK/UI/Learner Certification View")]
    public class LearnerCertificationView : MonoBehaviour
    {
        [SerializeField] internal Text   _header;
        [SerializeField] internal Image  _badgeBackground;
        [SerializeField] internal Text   _badgeText;
        [SerializeField] internal Text   _attemptsText;
        [SerializeField] internal Text   _certifiedText;
        [SerializeField] internal Text   _expiresText;
        [SerializeField] internal Text   _signOffText;
        [SerializeField] internal GameObject _content;
        [SerializeField] internal GameObject _emptyState;
        [SerializeField] internal Text   _emptyStateText;

        public string BadgeText => _badgeText != null ? _badgeText.text : string.Empty;
        public bool   IsShowingEmptyState => _emptyState != null && _emptyState.activeSelf;

        /// <param name="record">Null shows the empty state (no learner/assembly resolved yet).</param>
        public void Bind(LearnerRecord record, ProcedureBoardStyleSettings style = null)
        {
            style = ProcedureBoardStyleSettings.Resolve(style);

            ProcedureUI.SetActiveIfChanged(_emptyState, record == null);
            ProcedureUI.SetActiveIfChanged(_content, record != null);
            if (record == null) return;

            _header.text  = $"{record.learnerRef} — {record.assemblyID}";
            _header.color = style.textPrimary;

            Color accent = Accent(record.status, style);
            _badgeText.text  = record.status.ToString();
            _badgeText.color = style.Panel;
            _badgeBackground.color = accent;

            _attemptsText.text  = $"Assessment attempts: {record.assessmentAttempts}" +
                                   (record.assessmentAttempts > 0 ? $" (last {(record.lastAttemptPassed ? "passed" : "failed")})" : "");
            _attemptsText.color = style.textPrimary;

            _certifiedText.text  = string.IsNullOrEmpty(record.certifiedUtc) ? "Certified: never" : $"Certified: {record.certifiedUtc}";
            _certifiedText.color = style.TextSecondary;

            _expiresText.text  = string.IsNullOrEmpty(record.certifiedUtc) ? "" : string.IsNullOrEmpty(record.expiresUtc) ? "Expires: never" : $"Expires: {record.expiresUtc}";
            _expiresText.color = record.status == CertificationStatus.Expired || record.status == CertificationStatus.DueSoon ? accent : style.TextSecondary;
            ProcedureUI.SetActiveIfChanged(_expiresText.gameObject, !string.IsNullOrEmpty(_expiresText.text));

            bool signed = record.signOff != null && record.signOff.IsSigned;
            _signOffText.text  = signed ? $"Signed off by {record.signOff.signedBy} ({record.signOff.signedUtc})" : "Sign-off: none on record";
            _signOffText.color = signed ? style.success : style.TextSecondary;
        }

        /// <summary>Shown when no learner/assembly has been resolved yet (e.g. host hasn't set a learnerRef).</summary>
        public void ShowUnavailable(string reason)
        {
            ProcedureUI.SetActiveIfChanged(_emptyState, true);
            ProcedureUI.SetActiveIfChanged(_content, false);
            if (_emptyStateText != null) _emptyStateText.text = reason;
        }

        private static Color Accent(CertificationStatus status, ProcedureBoardStyleSettings style)
        {
            switch (status)
            {
                case CertificationStatus.Certified:     return style.success;
                case CertificationStatus.DueSoon:       return style.warningAmber;
                case CertificationStatus.Expired:       return style.error;
                default:                                return style.blocked;   // NeverCertified
            }
        }
    }
}
