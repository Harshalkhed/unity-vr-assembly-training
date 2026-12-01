using System.Collections.Generic;
using UnityEngine;
using VRAssemblySDK.Core;
using VRAssemblySDK.Sequence;
using VRAssemblySDK.StateMachine;
using VRAssemblySDK.UI.ProcedureBoard;

namespace VRAssemblySDK.Visuals.Feedback
{
    /// <summary>
    /// Runtime assembly flow visualiser.
    ///
    /// Renders a world-space billboard panel (via Canvas World Space) that displays:
    ///   - Current step number / total steps
    ///   - Instruction text for the current step
    ///   - Progress bar (filled fraction = completed steps / total)
    ///   - Optional hint text (shown after hint delay)
    ///
    /// Listens to <see cref="SequentialAssemblyController"/> events rather than
    /// polling per-frame. Updates are O(1) event-driven.
    ///
    /// DESIGN NOTE:
    ///   This component renders a world-space Canvas, which is fully compatible
    ///   with URP single-pass stereo rendering and Meta Quest. UI Toolkit and
    ///   Screen Space overlays are avoided because they do not render correctly
    ///   in multi-display VR scenarios.
    /// </summary>
    public class AssemblyFlowVisualizer : MonoBehaviour
    {
        // ── Inspector ──────────────────────────────────────────────────────

        [Header("References")]
        [SerializeField] private SequentialAssemblyController _controller;
        [Tooltip("Board/label chrome text. Empty = the SDK's English default.")]
        [SerializeField] private BoardStringTable _strings;

        [Header("UI References (World Space Canvas children)")]
        [SerializeField] private UnityEngine.UI.Text _stepLabel;
        [SerializeField] private UnityEngine.UI.Text _instructionText;
        [SerializeField] private UnityEngine.UI.Text _hintText;
        [SerializeField] private UnityEngine.UI.Image _progressBarFill;

        [Header("Settings")]
        [Tooltip("Time in seconds before hint is revealed after step starts.")]
        public float hintDelaySeconds = 15f;

        // ── Internal ───────────────────────────────────────────────────────

        private int   _totalSteps;
        private int   _completedSteps;
        private float _hintTimer;
        private bool  _hintShown;
        private string _pendingHint;

        // ── Lifecycle ──────────────────────────────────────────────────────

        private void OnEnable()
        {
            if (_controller != null)
            {
                _controller.OnStepStarted    += HandleStepStarted;
                _controller.OnStepCompleted  += HandleStepCompleted;
                _controller.OnAssemblyComplete += HandleAssemblyComplete;
            }
        }

        private void OnDisable()
        {
            if (_controller != null)
            {
                _controller.OnStepStarted    -= HandleStepStarted;
                _controller.OnStepCompleted  -= HandleStepCompleted;
                _controller.OnAssemblyComplete -= HandleAssemblyComplete;
            }
        }

        private void Update()
        {
            // Hint timer
            if (!_hintShown && _pendingHint != null)
            {
                _hintTimer += Time.deltaTime;
                if (_hintTimer >= hintDelaySeconds)
                    ShowHint();
            }
        }

        // ── Event handlers ─────────────────────────────────────────────────

        private void HandleStepStarted(int stepIndex, string instruction, string hint, int totalSteps)
        {
            _totalSteps    = totalSteps;
            _pendingHint   = hint;
            _hintTimer     = 0f;
            _hintShown     = false;

            if (_stepLabel != null)
                _stepLabel.text = $"Step {stepIndex + 1} / {_totalSteps}";

            if (_instructionText != null)
                _instructionText.text = instruction;

            if (_hintText != null)
            {
                _hintText.text    = string.Empty;
                _hintText.enabled = false;
            }

            UpdateProgress();
        }

        private void HandleStepCompleted(int stepIndex)
        {
            _completedSteps = stepIndex + 1;
            UpdateProgress();
        }

        private void HandleAssemblyComplete()
        {
            var strings = BoardStringTable.Resolve(_strings);

            if (_instructionText != null)
                _instructionText.text = strings.assemblyCompleteMessage;

            if (_stepLabel != null)
                _stepLabel.text = strings.doneMessage;

            if (_progressBarFill != null)
                _progressBarFill.fillAmount = 1f;
        }

        // ── Internal helpers ───────────────────────────────────────────────

        private void UpdateProgress()
        {
            if (_progressBarFill != null && _totalSteps > 0)
                _progressBarFill.fillAmount = (float)_completedSteps / _totalSteps;
        }

        private void ShowHint()
        {
            _hintShown = true;
            if (_hintText != null && !string.IsNullOrEmpty(_pendingHint))
            {
                _hintText.text    = $"Hint: {_pendingHint}";
                _hintText.enabled = true;
            }
        }
    }
}
