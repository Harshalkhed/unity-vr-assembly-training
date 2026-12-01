using System;
using UnityEngine;
using UnityEngine.UI;

namespace VRAssemblySDK.UI.ProcedureBoard
{
    /// <summary>
    /// DETAILS / HINT / RESET buttons. Raises intent events only — the
    /// controller decides what they mean. RESET is a two-press action: the first
    /// press arms it ("CONFIRM RESET?"), the second within the timeout raises
    /// <see cref="ResetConfirmed"/>; otherwise it silently disarms.
    ///
    /// RESET is also the retry gate's affordance (PRD FR 3/6.5): when blocked (<c>TrainingProgressionSystem.
    /// CanRetry</c> is false because attempts are exhausted), the button disables and shows why instead of
    /// RESET; when remediation must be acknowledged first, one press raises <see cref="AcknowledgeRequested"/>
    /// instead of arming the confirm step — only after that does pressing behave like a normal reset.
    /// </summary>
    [AddComponentMenu("VR Assembly SDK/UI/Procedure Board Action Bar")]
    public class ProcedureBoardActionBar : MonoBehaviour
    {
        [SerializeField] internal Button _detailsButton;
        [SerializeField] internal Text   _detailsLabel;
        [SerializeField] internal Image  _detailsFrame;
        [SerializeField] internal Button _hintButton;
        [SerializeField] internal Text   _hintLabel;
        [SerializeField] internal Image  _hintFrame;
        [SerializeField] internal Button _resetButton;
        [SerializeField] internal Text   _resetLabel;
        [SerializeField] internal Image  _resetFrame;
        [SerializeField, Min(1f)] private float _confirmTimeoutSeconds = 4f;

        public event Action DetailsPressed;
        public event Action HintPressed;
        public event Action ResetConfirmed;
        /// <summary>Raised instead of <see cref="ResetConfirmed"/> when the retry gate (see Refresh's
        /// retryNeedsAcknowledgment param) requires the remediation guidance to be acknowledged first.</summary>
        public event Action AcknowledgeRequested;

        private bool  _wired;
        private float _confirmRemaining;
        private ProcedureBoardStyleSettings _style;
        private BoardStringTable _strings;
        private bool _retryBlocked;
        private bool _retryNeedsAcknowledgment;

        public bool IsConfirmingReset { get; private set; }
        public string ResetLabelText  => _resetLabel != null ? _resetLabel.text : string.Empty;
        public bool HintInteractable  => _hintButton != null && _hintButton.interactable;
        public bool ResetInteractable => _resetButton == null || _resetButton.interactable;

        private void OnDestroy()
        {
            if (_detailsButton != null) _detailsButton.onClick.RemoveListener(PressDetails);
            if (_hintButton    != null) _hintButton.onClick.RemoveListener(PressHint);
            if (_resetButton   != null) _resetButton.onClick.RemoveListener(PressReset);
        }

        private void EnsureWired()
        {
            if (_wired) return;
            _wired = true;
            if (_detailsButton != null) _detailsButton.onClick.AddListener(PressDetails);
            if (_hintButton    != null) _hintButton.onClick.AddListener(PressHint);
            if (_resetButton   != null) _resetButton.onClick.AddListener(PressReset);
        }

        public void Refresh(ProcedureBoardStyleSettings style, bool detailsOpen, bool hintAvailable, bool hintShown, BoardStringTable strings = null,
                             bool retryBlocked = false, bool retryNeedsAcknowledgment = false)
        {
            EnsureWired();
            _style   = ProcedureBoardStyleSettings.Resolve(style);
            _strings = BoardStringTable.Resolve(strings);
            _retryBlocked = retryBlocked;
            _retryNeedsAcknowledgment = !retryBlocked && retryNeedsAcknowledgment;   // blocked takes priority
            if ((_retryBlocked || _retryNeedsAcknowledgment) && IsConfirmingReset) IsConfirmingReset = false;

            _detailsLabel.text  = detailsOpen ? _strings.hideDetailsButton : _strings.detailsButton;
            _detailsFrame.color = detailsOpen ? _style.focusCyan : _style.Border;

            _hintButton.interactable = hintAvailable;
            _hintLabel.text  = !hintAvailable ? _strings.noHintButton : hintShown ? _strings.hideHintButton : _strings.hintHeader;
            _hintFrame.color = hintShown ? _style.focusCyan : _style.Border;

            _detailsLabel.color = _style.textPrimary;
            _hintLabel.color    = hintAvailable ? _style.textPrimary : _style.TextSecondary;
            ApplyResetVisual();
        }

        public void PressDetails() { EnsureWired(); DisarmReset(); DetailsPressed?.Invoke(); }
        public void PressHint()    { EnsureWired(); DisarmReset(); HintPressed?.Invoke(); }

        public void PressReset()
        {
            EnsureWired();
            if (_retryBlocked) return;   // instructor review needed — nothing the learner can do here
            if (_retryNeedsAcknowledgment) { AcknowledgeRequested?.Invoke(); return; }
            if (!IsConfirmingReset)
            {
                IsConfirmingReset = true;
                _confirmRemaining = _confirmTimeoutSeconds;
                ApplyResetVisual();
                return;
            }
            DisarmReset();
            ResetConfirmed?.Invoke();
        }

        public void DisarmReset()
        {
            if (!IsConfirmingReset) return;
            IsConfirmingReset = false;
            ApplyResetVisual();
        }

        /// <summary>Advances the confirmation timeout. Public so tests can drive it deterministically.</summary>
        public void Tick(float deltaSeconds)
        {
            if (!IsConfirmingReset) return;
            _confirmRemaining -= deltaSeconds;
            if (_confirmRemaining <= 0f) DisarmReset();
        }

        private void Update() => Tick(Time.unscaledDeltaTime);

        private void ApplyResetVisual()
        {
            if (_resetLabel == null) return;
            var style = ProcedureBoardStyleSettings.Resolve(_style);
            var strings = BoardStringTable.Resolve(_strings);

            if (_resetButton != null) _resetButton.interactable = !_retryBlocked;

            if (_retryBlocked)
            {
                _resetLabel.text  = strings.retryExhaustedButton;
                _resetLabel.color = style.error;
                _resetFrame.color = style.error;
                return;
            }
            if (_retryNeedsAcknowledgment)
            {
                _resetLabel.text  = strings.acknowledgeRemediationButton;
                _resetLabel.color = style.warningAmber;
                _resetFrame.color = style.warningAmber;
                return;
            }
            _resetLabel.text  = IsConfirmingReset ? strings.confirmResetButton : strings.resetButton;
            _resetLabel.color = IsConfirmingReset ? style.error : style.textPrimary;
            _resetFrame.color = IsConfirmingReset ? style.error : style.Border;
        }
    }
}
