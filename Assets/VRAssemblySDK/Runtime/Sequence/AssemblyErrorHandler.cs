using System;
using System.Collections.Generic;
using UnityEngine;
using VRAssemblySDK.Core;
using VRAssemblySDK.Events;
using VRAssemblySDK.Interfaces;
using VRAssemblySDK.Validation;

namespace VRAssemblySDK.Sequence
{
    /// <summary>
    /// Phase 3B — Assembly Error Handler
    ///
    /// Central error management for assembly training sessions.
    ///
    /// Integrates with RuntimePlacementValidator to:
    ///   - Aggregate per-part and per-session error counts.
    ///   - Classify errors (wrong part, wrong orientation, wrong step order).
    ///   - Trigger visual/audio error feedback via IFeedbackProvider.
    ///   - Expose error data to training hooks (LMS, analytics, instructor view).
    ///   - Drive error recovery: eject wrong parts, re-enable sockets, update state.
    ///
    /// All error data is available as a SessionErrorReport at end of session.
    /// </summary>
    public class AssemblyErrorHandler : MonoBehaviour, ISessionResettable
    {
        // ── Inspector ─────────────────────────────────────────────────────

        [Header("Validation")]
        [SerializeField] private RuntimePlacementValidator _validator;

        [Header("Error Configuration")]
        [Tooltip("Maximum errors before session is flagged as 'requires review'.")]
        [SerializeField] private int _reviewThreshold = 3;

        [Tooltip("When true, each error triggers an audio + haptic warning.")]
        [SerializeField] private bool _playErrorFeedback = true;

        // ── Data types ────────────────────────────────────────────────────

        [Serializable]
        public struct ErrorRecord
        {
            public float     Timestamp;
            public string    PartID;
            public string    SocketID;
            public RuntimePlacementValidator.PlacementResult ErrorType;
            public string    Message;
        }

        [Serializable]
        public class SessionErrorReport
        {
            public int              TotalErrors;
            public bool             RequiresReview;
            public float            SessionDuration;
            public List<ErrorRecord> Errors = new();
            public Dictionary<string, int> ErrorsByPart = new();
        }

        // ── Runtime state ─────────────────────────────────────────────────

        private readonly SessionErrorReport _report = new();
        private float _sessionStartTime;

        // ── Events ────────────────────────────────────────────────────────

        /// <summary>Raised on each placement error with the error record.</summary>
        public event Action<ErrorRecord> OnErrorOccurred;

        /// <summary>Raised when error count crosses the review threshold.</summary>
        public event Action<SessionErrorReport> OnReviewThresholdExceeded;

        // ── Lifecycle ─────────────────────────────────────────────────────

        private void Awake()
        {
            if (_validator == null)
                _validator = GetComponent<RuntimePlacementValidator>();

            if (_validator == null)
                _validator = FindAnyObjectByType<RuntimePlacementValidator>();
        }

        private void Start()
        {
            if (_validator != null)
                _validator.OnPlacementValidated += HandleValidationResult;

            _sessionStartTime = Time.time;

            if (_session == null) _session = FindAnyObjectByType<AssemblySessionManager>();
            _session?.RegisterResettable(this);   // error tallies are per-attempt
        }

        [Header("Session Manager (auto-found if null)")]
        [SerializeField] private AssemblySessionManager _session;

        /// <summary>Session reset: a new attempt starts with a clean error record.</summary>
        public void ResetForSession() => ResetErrors();

        private void OnDestroy()
        {
            _session?.UnregisterResettable(this);
            if (_validator != null)
                _validator.OnPlacementValidated -= HandleValidationResult;
        }

        // ── Validation handling ───────────────────────────────────────────

        private void HandleValidationResult(RuntimePlacementValidator.PlacementValidationResult result)
        {
            if (result.Result == RuntimePlacementValidator.PlacementResult.Correct) return;

            var record = new ErrorRecord
            {
                Timestamp = Time.time - _sessionStartTime,
                PartID    = result.PartID,
                SocketID  = result.SocketID,
                ErrorType = result.Result,
                Message   = result.DiagnosticMessage
            };

            RecordError(record);
        }

        private void RecordError(ErrorRecord record)
        {
            _report.Errors.Add(record);
            _report.TotalErrors++;

            if (!_report.ErrorsByPart.TryAdd(record.PartID, 1))
                _report.ErrorsByPart[record.PartID]++;

            OnErrorOccurred?.Invoke(record);

            if (_report.TotalErrors == _reviewThreshold)
            {
                _report.RequiresReview = true;
                OnReviewThresholdExceeded?.Invoke(_report);
            }

            SDKLog.Warn($"[VRAssemblySDK] Assembly error #{_report.TotalErrors}: " +
                             $"{record.ErrorType} — {record.Message}");
        }

        // ── Public API ────────────────────────────────────────────────────

        /// <summary>
        /// Returns the finalized session error report.
        /// Call at end of session (after AssemblyCompletedChannel fires).
        /// </summary>
        public SessionErrorReport GetFinalReport()
        {
            _report.SessionDuration = Time.time - _sessionStartTime;
            _report.RequiresReview  = _report.TotalErrors >= _reviewThreshold;
            return _report;
        }

        public int TotalErrors => _report.TotalErrors;
        public bool RequiresReview => _report.RequiresReview;

        /// <summary>
        /// Resets all error tracking for a new session attempt.
        /// </summary>
        public void ResetErrors()
        {
            _report.Errors.Clear();
            _report.ErrorsByPart.Clear();
            _report.TotalErrors    = 0;
            _report.RequiresReview = false;
            _sessionStartTime      = Time.time;

            _validator?.ResetErrorCounts();
        }

        /// <summary>
        /// Returns the number of errors recorded for a specific part.
        /// Useful for highlighting frequently-misplaced parts in instructor dashboards.
        /// </summary>
        public int GetErrorsForPart(string partID)
        {
            _report.ErrorsByPart.TryGetValue(partID, out int count);
            return count;
        }
    }
}
