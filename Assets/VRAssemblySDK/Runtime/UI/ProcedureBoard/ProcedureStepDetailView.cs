using System;
using UnityEngine;
using UnityEngine.UI;

namespace VRAssemblySDK.UI.ProcedureBoard
{
    /// <summary>
    /// Detail panel for the focused step: title, one-line instruction, optional
    /// reference image, safety note, tools, target part, hint, remediation guidance
    /// (PRD FR 3/6.5 — shown only while this step is flagged in the current failed
    /// attempt's RemediationPlan), and an expandable "more details" section. Every
    /// optional field collapses out of the layout when empty so sparse authored
    /// data never leaves gaps or broken rows.
    /// </summary>
    [AddComponentMenu("VR Assembly SDK/UI/Procedure Step Detail View")]
    public class ProcedureStepDetailView : MonoBehaviour
    {
        [SerializeField] internal Text       _title;
        [SerializeField] internal Text       _instruction;
        [SerializeField] internal Image      _media;
        [SerializeField] internal GameObject _targetRow;
        [SerializeField] internal Text       _targetText;
        [SerializeField] internal GameObject _safetyPanel;
        [SerializeField] internal Image      _safetyAccent;
        [SerializeField] internal Text       _safetyHeader;
        [SerializeField] internal Text       _safetyText;
        [SerializeField] internal GameObject _toolsPanel;
        [SerializeField] internal Text       _toolsHeader;
        [SerializeField] internal Text       _toolsText;
        [SerializeField] internal GameObject _hintPanel;
        [SerializeField] internal Text       _hintHeader;
        [SerializeField] internal Text       _hintText;
        [SerializeField] internal GameObject _remediationPanel;
        [SerializeField] internal Image      _remediationAccent;
        [SerializeField] internal Text       _remediationHeader;
        [SerializeField] internal Text       _remediationText;
        [SerializeField] internal GameObject _moreDetailsPanel;
        [SerializeField] internal Text       _moreDetailsText;
        [SerializeField] internal Button     _moreButton;
        [SerializeField] internal Text       _moreButtonLabel;
        [SerializeField] internal GameObject _emptyState;
        [SerializeField] internal GameObject _content;

        /// <summary>Raised when the learner presses the "view more details" button.</summary>
        public event Action MoreDetailsPressed;

        private bool _wired;

        public string TitleText        => _title != null ? _title.text : string.Empty;
        public bool   SafetyVisible    => _safetyPanel != null && _safetyPanel.activeSelf;
        public bool   ToolsVisible     => _toolsPanel != null && _toolsPanel.activeSelf;
        public bool   HintVisible      => _hintPanel != null && _hintPanel.activeSelf;
        public bool   RemediationVisible => _remediationPanel != null && _remediationPanel.activeSelf;
        public bool   MoreVisible      => _moreDetailsPanel != null && _moreDetailsPanel.activeSelf;
        public bool   MoreButtonVisible => _moreButton != null && _moreButton.gameObject.activeSelf;

        private void OnDestroy()
        {
            if (_moreButton != null) _moreButton.onClick.RemoveListener(HandleMore);
        }

        private void HandleMore() => MoreDetailsPressed?.Invoke();

        /// <param name="vm">Null shows the empty state.</param>
        public void Bind(ProcedureStepViewModel vm, ProcedureBoardStyleSettings style,
                         bool detailsExpanded, bool showHint, BoardStringTable strings = null)
        {
            if (!_wired && _moreButton != null) { _moreButton.onClick.AddListener(HandleMore); _wired = true; }
            style = ProcedureBoardStyleSettings.Resolve(style);
            strings = BoardStringTable.Resolve(strings);

            ProcedureUI.SetActiveIfChanged(_emptyState, vm == null);
            ProcedureUI.SetActiveIfChanged(_content,    vm != null);
            if (vm == null) return;

            _title.text = vm.Title;
            _title.color = style.textPrimary;
            _instruction.text  = vm.Preview;
            _instruction.color = style.textPrimary;

            // Reference media
            bool hasMedia = vm.Media != null;
            _media.sprite = vm.Media;
            _media.preserveAspect = true;
            ProcedureUI.SetActiveIfChanged(_media.gameObject, hasMedia);

            // Target part identity
            bool hasTarget = !string.IsNullOrEmpty(vm.TargetParts);
            ProcedureUI.SetActiveIfChanged(_targetRow, hasTarget);
            if (hasTarget) { _targetText.text = strings.targetPrefix + vm.TargetParts; _targetText.color = style.focusCyan; }

            // Remediation — surfaced only while this step is flagged in the current attempt's RemediationPlan
            // (set by ProcedureBoardViewModelFactory.Build). Critical gets the error accent; a warning-level
            // flag gets the same amber accent as a safety note, since it's the same "pay attention" register.
            bool hasRemediation = !string.IsNullOrWhiteSpace(vm.RemediationGuidance);
            ProcedureUI.SetActiveIfChanged(_remediationPanel, hasRemediation);
            if (hasRemediation)
            {
                Color accent = vm.RemediationCritical ? style.error : style.warningAmber;
                _remediationAccent.color = accent;
                _remediationHeader.text  = strings.remediationHeader;
                _remediationHeader.color = accent;
                _remediationText.text    = vm.RemediationGuidance;
                _remediationText.color   = style.textPrimary;
            }

            // Safety note — amber accent + text label + header, never colour alone
            bool hasSafety = !string.IsNullOrWhiteSpace(vm.SafetyNote);
            ProcedureUI.SetActiveIfChanged(_safetyPanel, hasSafety);
            if (hasSafety)
            {
                _safetyAccent.color = style.warningAmber;
                _safetyHeader.text  = strings.safetyNoteHeader;
                _safetyHeader.color = style.warningAmber;
                _safetyText.text    = vm.SafetyNote;
                _safetyText.color   = style.textPrimary;
            }

            // Tools
            string tools = FormatTools(vm.Tools);
            bool hasTools = tools.Length > 0;
            ProcedureUI.SetActiveIfChanged(_toolsPanel, hasTools);
            if (hasTools)
            {
                _toolsHeader.text  = strings.toolsRequiredHeader;
                _toolsHeader.color = style.focusCyan;
                _toolsText.text    = tools;
                _toolsText.color   = style.textPrimary;
            }

            // Hint (revealed on request; never changes completion)
            bool hint = showHint && !string.IsNullOrWhiteSpace(vm.Hint);
            ProcedureUI.SetActiveIfChanged(_hintPanel, hint);
            if (hint)
            {
                _hintHeader.text  = strings.hintHeader;
                _hintHeader.color = style.focusCyan;
                _hintText.text    = vm.Hint;
                _hintText.color   = style.textPrimary;
            }

            // Progressive disclosure
            bool hasDetail = !string.IsNullOrWhiteSpace(vm.Detail);
            ProcedureUI.SetActiveIfChanged(_moreButton.gameObject, hasDetail);
            ProcedureUI.SetActiveIfChanged(_moreDetailsPanel, hasDetail && detailsExpanded);
            if (hasDetail)
            {
                _moreButtonLabel.text  = detailsExpanded ? strings.hideDetailsButton : strings.viewMoreDetailsButton;
                _moreButtonLabel.color = style.textPrimary;
                _moreDetailsText.text  = vm.Detail;
                _moreDetailsText.color = style.textPrimary;
            }
        }

        private static string FormatTools(System.Collections.Generic.IReadOnlyList<string> tools)
        {
            if (tools == null || tools.Count == 0) return string.Empty;
            var sb = new System.Text.StringBuilder();
            foreach (var t in tools)
            {
                if (string.IsNullOrWhiteSpace(t)) continue;
                if (sb.Length > 0) sb.Append('\n');
                sb.Append("• ").Append(t.Trim());
            }
            return sb.ToString();
        }
    }
}
