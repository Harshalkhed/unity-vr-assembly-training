using System;
using System.Collections.Generic;
using UnityEngine;
using VRAssemblySDK.Attempts;
using VRAssemblySDK.Core;
using VRAssemblySDK.Events;
using VRAssemblySDK.Interfaces;

namespace VRAssemblySDK.Sequence
{
    /// <summary>
    /// Phase 3B — Training Progression System
    ///
    /// Provides the LIVE training layer that sits above the core assembly logic: per-step timing, a running
    /// score estimate during the attempt (<see cref="OnScoreUpdated"/>), and retry tracking. Consumed by LMS
    /// connectors, instructor dashboards, and analytics pipelines.
    ///
    /// Reconciled with <see cref="Attempts.AttemptScorer"/> (the durable, trail-based scorer added later): when
    /// an <see cref="AttemptRecorder"/> is present in the scene, <see cref="TrainingResult.Passed"/> and
    /// <see cref="TrainingResult.OverallScore"/> are taken from <c>AttemptScorer.Score</c> against that attempt's
    /// actual record — the SAME number an instructor or LMS re-scoring the stored attempt later would get — so
    /// there is exactly one pass/fail verdict, not two that can disagree. This component's own weighted time/
    /// accuracy/order formula becomes the fallback (used as before) only when no recorder is present, and still
    /// drives the LIVE <see cref="OnScoreUpdated"/> preview either way — AttemptScorer is post-hoc only and has
    /// nothing to say about the score mid-attempt.
    ///
    /// When reconciled AND failed, also builds a <see cref="Attempts.RemediationPlan"/> (<see cref="CurrentRemediationPlan"/>)
    /// and gates <see cref="TryRetry"/> by it (PRD FR 3/6.5) — see that method's doc. Only a reconciled result has
    /// the step-level evidence a plan needs; the fallback formula alone never produces one.
    ///
    /// A known gap this does not fix: the live preview does not yet drop to 0 the instant a critical safety
    /// violation happens (it has no <c>AssemblySessionManager.OnForbiddenActionAttempted</c> subscription) — only
    /// the FINAL result is correct about that. Left alone to keep this change about reconciling the final verdict,
    /// not rebuilding the live preview.
    ///
    /// Architecture:
    ///   Subscribes to event channels from Phase 2 and Phase 3A.
    ///   Does NOT write to those channels — purely a consumer.
    ///   This keeps training data collection fully decoupled from assembly logic.
    /// </summary>
    public class TrainingProgressionSystem : MonoBehaviour, ISessionResettable
    {
        // ── Inspector ─────────────────────────────────────────────────────

        [Header("Event Channels")]
        [SerializeField] private AssemblyEventRegistry _events;

        [Header("Scoring Weights (must sum to 1.0)")]
        [Range(0f, 1f)]
        [SerializeField] private float _timeWeight        = 0.3f;
        [Range(0f, 1f)]
        [SerializeField] private float _accuracyWeight    = 0.5f;
        [Range(0f, 1f)]
        [SerializeField] private float _orderWeight       = 0.2f;

        [Header("Benchmark")]
        [Tooltip("Expert completion time in seconds used to normalise the time score.")]
        [SerializeField] private float _expertCompletionTime = 120f;

        [Header("Pass Threshold (fallback only — used when no AttemptRecorder is present)")]
        [Tooltip("Minimum overall score (0-1) to mark the session as 'passed'.")]
        [Range(0f, 1f)]
        [SerializeField] private float _passThreshold = 0.75f;

        [Header("Reconciliation with AttemptScorer (optional — auto-found if null)")]
        [Tooltip("When present, the FINAL Passed/OverallScore come from AttemptScorer.Score against this recorder's " +
                 "attempt, not from this component's own formula. Leave null to keep this component fully standalone.")]
        [SerializeField] private AttemptRecorder _recorder;
        [Tooltip("Policy AttemptScorer uses. Null = the SDK default (see AttemptScoringPolicy).")]
        [SerializeField] private AttemptScoringPolicy _scoringPolicy;
        [Tooltip("Retry rules (max attempts, remediation-before-retry) applied after a FAILED, reconciled attempt. " +
                 "Null = the SDK default (unlimited retries, unenforced — see RemediationPolicy). Has no effect " +
                 "when there is no AttemptRecorder, since there is nothing to build a plan from.")]
        [SerializeField] private RemediationPolicy _remediationPolicy;

        // ── Data types ────────────────────────────────────────────────────

        [Serializable]
        public struct StepTiming
        {
            public int   StepIndex;
            public float StartTime;
            public float EndTime;
            public float Duration => EndTime - StartTime;
        }

        [Serializable]
        public class TrainingResult
        {
            public int       AttemptNumber;
            public float     TotalDuration;
            public float     TimeScore;
            public float     AccuracyScore;
            public float     OrderScore;
            public float     OverallScore;
            public bool      Passed;
            public int       TotalErrors;
            public int       TotalSteps;
            public List<StepTiming> StepTimings = new();
            public string    AssemblyID;
            public DateTime  CompletedAt;

            /// <summary>True when Passed/OverallScore came from AttemptScorer against the real attempt record, not this component's own formula.</summary>
            public bool Reconciled;
            /// <summary>Why it failed, from AttemptScorer — empty when Reconciled is false (the fallback formula gives no reasons, only a number).</summary>
            public List<AttemptFailReason> FailReasons = new();
        }

        // ── Runtime state ─────────────────────────────────────────────────

        private int         _attemptNumber        = 1;
        private float       _sessionStartTime;
        private int         _currentStep;
        private float       _currentStepStartTime;
        private int         _totalErrors;
        private int         _outOfOrderCount;
        private int         _expectedNextStep;
        private bool        _sessionActive;

        private readonly List<StepTiming> _stepTimings = new();

        // Error counter reference (optional)
        private AssemblyErrorHandler _errorHandler;

        private RemediationPlan _lastRemediationPlan;
        private bool _remediationAcknowledged;

        // ── Events ────────────────────────────────────────────────────────

        public event Action<TrainingResult> OnTrainingComplete;
        public event Action<int, float>     OnStepCompleted;   // (stepIndex, duration)
        public event Action<float>          OnScoreUpdated;    // live score 0-1
        /// <summary>Raised instead of starting a new attempt when <see cref="RetrySession"/> is refused by the remediation gate.</summary>
        public event Action<RetryDecision>  OnRetryBlocked;

        // ── Lifecycle ─────────────────────────────────────────────────────

        private void Awake()
        {
            _errorHandler = GetComponentInChildren<AssemblyErrorHandler>();
        }

        private void Start()
        {
            SubscribeToEvents();
            BeginSession();

            if (_session == null) _session = FindAnyObjectByType<AssemblySessionManager>();
            _session?.RegisterResettable(this);   // a session reset is a new attempt

            // Reconciliation must happen AFTER AttemptRecorder closes its record, which happens on this SAME
            // C# event (both are raised, in order, from AssemblySessionManager.CompleteAssembly — the event
            // CHANNEL first, this instance event second). Subscribing here, not to the channel, is what makes
            // HandleSessionCompleted run strictly after AttemptRecorder's own handler.
            if (_session != null) _session.OnSessionCompleted += HandleSessionCompleted;

            if (_recorder == null) _recorder = FindAnyObjectByType<AttemptRecorder>();
        }

        [Header("Session Manager (auto-found if null)")]
        [SerializeField] private AssemblySessionManager _session;

        /// <summary>Session reset restarts timing, error and order tallies as a new attempt.</summary>
        public void ResetForSession() => RetrySession();

        private void OnDestroy()
        {
            _session?.UnregisterResettable(this);
            if (_session != null) _session.OnSessionCompleted -= HandleSessionCompleted;
            UnsubscribeFromEvents();
        }

        // ── Event subscription ────────────────────────────────────────────

        private void SubscribeToEvents()
        {
            if (_events == null) return;
            if (_events.onStepCompleted  != null) _events.onStepCompleted.OnEventRaised  += HandleStepCompleted;
            if (_events.onAssemblyCompleted != null) _events.onAssemblyCompleted.OnEventRaised += HandleAssemblyCompleted;
        }

        private void UnsubscribeFromEvents()
        {
            if (_events == null) return;
            if (_events.onStepCompleted  != null) _events.onStepCompleted.OnEventRaised  -= HandleStepCompleted;
            if (_events.onAssemblyCompleted != null) _events.onAssemblyCompleted.OnEventRaised -= HandleAssemblyCompleted;
        }

        // ── Session control ───────────────────────────────────────────────

        private void BeginSession()
        {
            _sessionStartTime     = Time.time;
            _currentStep          = 0;
            _currentStepStartTime = Time.time;
            _totalErrors          = 0;
            _outOfOrderCount      = 0;
            _expectedNextStep     = 0;
            _sessionActive        = true;
            _stepTimings.Clear();
            _lastRemediationPlan   = null;
            _remediationAcknowledged = false;
        }

        /// <summary>Unconditional — called by <see cref="ResetForSession"/> AFTER the session has already
        /// physically reset, so this component's bookkeeping must always follow reality. Use <see cref="TryRetry"/>
        /// instead to ask for a new attempt subject to the remediation gate (see class/<see cref="CanRetry"/> docs).</summary>
        public void RetrySession()
        {
            _attemptNumber++;
            BeginSession();
        }

        /// <summary>
        /// Starts a new attempt via a full session reset (<see cref="AssemblySessionManager.ResetSession"/>),
        /// gated by the last failed attempt's remediation plan (PRD FR 3/6.5: explicit, testable retry rules).
        /// Returns false and raises <see cref="OnRetryBlocked"/> instead of resetting when <see cref="CanRetry"/>
        /// is false — the caller decides what to show the learner/instructor (e.g. "attempts exhausted, see your
        /// instructor" or "review the remediation guidance first").
        /// </summary>
        public bool TryRetry()
        {
            if (!CanRetry)
            {
                OnRetryBlocked?.Invoke(CurrentRetryDecision);
                return false;
            }
            _session?.ResetSession();
            return true;
        }

        /// <summary>Clears the <see cref="RetryDecision.RequiresRemediationFirst"/> block so <see cref="TryRetry"/>
        /// will proceed. Has no effect on <see cref="RetryDecision.Exhausted"/> — that needs instructor review, not acknowledgment.</summary>
        public void AcknowledgeRemediation() => _remediationAcknowledged = true;

        // ── Step event handling ───────────────────────────────────────────

        private void HandleStepCompleted(StepCompletedPayload payload)
        {
            if (!_sessionActive) return;

            float now = Time.time;

            _stepTimings.Add(new StepTiming
            {
                StepIndex = payload.StepIndex,
                StartTime = _currentStepStartTime,
                EndTime   = now
            });

            // Out-of-order detection
            if (payload.StepIndex != _expectedNextStep)
                _outOfOrderCount++;

            float stepDuration = now - _currentStepStartTime;
            _currentStepStartTime = now;
            _expectedNextStep     = payload.NextStepIndex;

            OnStepCompleted?.Invoke(payload.StepIndex, stepDuration);
            OnScoreUpdated?.Invoke(ComputeLiveScore(payload.StepIndex + 1, payload.IsAssemblyComplete ? payload.StepIndex + 1 : -1));
        }

        // Built in HandleAssemblyCompleted, finalized (and OnTrainingComplete raised) in HandleSessionCompleted —
        // see the Start()/OnDestroy() comment for why reconciliation needs the later of the two events.
        private TrainingResult _pendingResult;

        private void HandleAssemblyCompleted(AssemblyCompletedPayload payload)
        {
            if (!_sessionActive) return;
            _sessionActive = false;

            _totalErrors = _errorHandler != null
                ? _errorHandler.TotalErrors
                : 0;

            _pendingResult = BuildResult(payload);

            // No recorder to wait on — finalize immediately, exactly as before reconciliation existed.
            if (_recorder == null) FinalizeResult();
        }

        // Fires once AttemptRecorder (if present) has already closed its record for this completion.
        private void HandleSessionCompleted() => FinalizeResult();

        private void FinalizeResult()
        {
            if (_pendingResult == null) return;
            var result = _pendingResult;
            _pendingResult = null;

            Reconcile(result);
            OnTrainingComplete?.Invoke(result);

            SDKLog.Info($"[VRAssemblySDK] Training complete. Score: {result.OverallScore:P0} | Passed: {result.Passed}" +
                        (result.Reconciled ? " (reconciled with AttemptScorer)" : " (this component's own formula — no AttemptRecorder present)"));
        }

        // ── Scoring ───────────────────────────────────────────────────────

        private TrainingResult BuildResult(AssemblyCompletedPayload payload)
        {
            float duration     = payload.ElapsedSeconds;
            float timeScore    = ComputeTimeScore(duration);
            float accuracyScore = ComputeAccuracyScore(_totalErrors, payload.TotalSteps);
            float orderScore   = ComputeOrderScore(_outOfOrderCount, payload.TotalSteps);

            float overall = timeScore     * _timeWeight
                          + accuracyScore * _accuracyWeight
                          + orderScore    * _orderWeight;

            return new TrainingResult
            {
                AttemptNumber  = _attemptNumber,
                TotalDuration  = duration,
                TimeScore      = timeScore,
                AccuracyScore  = accuracyScore,
                OrderScore     = orderScore,
                OverallScore   = Mathf.Clamp01(overall),
                Passed         = overall >= _passThreshold,
                TotalErrors    = _totalErrors,
                TotalSteps     = payload.TotalSteps,
                StepTimings    = new List<StepTiming>(_stepTimings),
                AssemblyID     = payload.AssemblyID,
                CompletedAt    = DateTime.UtcNow
            };
        }

        /// <summary>
        /// Overrides Passed/OverallScore with AttemptScorer's verdict on the actual recorded attempt, when a
        /// recorder is present — the single reconciliation point between the two scoring mechanisms (see class doc).
        /// </summary>
        private void Reconcile(TrainingResult result)
        {
            var record = _recorder != null ? _recorder.Current?.Record : null;
            if (record == null) return;   // no recorder in the scene — this component's own formula stands, as always

            var score = AttemptScorer.Score(record, _scoringPolicy);
            result.OverallScore = score.overallScore;
            result.Passed = score.passed;
            result.Reconciled = true;
            result.FailReasons = score.failReasons;

            // Only a reconciled (trail-based) result has the evidence (record + definition) a plan needs —
            // this component's own fallback formula gives no step-level reasons to build guidance from.
            _lastRemediationPlan = score.passed
                ? null
                : Remediator.Build(score, record, _session?.Definition, _remediationPolicy, result.AttemptNumber);
            _remediationAcknowledged = false;
        }

        private float ComputeTimeScore(float duration)
        {
            if (_expertCompletionTime <= 0f) return 1f;
            // Score of 1 at expert time, decays to 0 at 3× expert time
            float ratio = duration / _expertCompletionTime;
            return Mathf.Clamp01(1f - (ratio - 1f) / 2f);
        }

        private static float ComputeAccuracyScore(int errors, int totalSteps)
        {
            if (totalSteps <= 0) return 1f;
            return Mathf.Clamp01(1f - (float)errors / (totalSteps * 2f));
        }

        private static float ComputeOrderScore(int outOfOrder, int totalSteps)
        {
            if (totalSteps <= 0) return 1f;
            return Mathf.Clamp01(1f - (float)outOfOrder / totalSteps);
        }

        /// <summary>Rough live score estimate during the session.</summary>
        private float ComputeLiveScore(int stepsCompleted, int totalSteps)
        {
            float elapsed      = Time.time - _sessionStartTime;
            float timeScore    = ComputeTimeScore(elapsed);
            float accuracyScore = ComputeAccuracyScore(_totalErrors, Mathf.Max(1, stepsCompleted));
            float orderScore   = ComputeOrderScore(_outOfOrderCount, Mathf.Max(1, stepsCompleted));

            return timeScore  * _timeWeight
                 + accuracyScore * _accuracyWeight
                 + orderScore * _orderWeight;
        }

        // ── Public API ────────────────────────────────────────────────────

        public int   AttemptNumber  => _attemptNumber;
        public bool  SessionActive  => _sessionActive;
        public float PassThreshold  => _passThreshold;

        /// <summary>Remediation guidance for the last failed, reconciled attempt. Null when the last attempt
        /// passed, had no recorder to reconcile against, or no attempt has completed yet.</summary>
        public RemediationPlan CurrentRemediationPlan => _lastRemediationPlan;
        /// <summary>Whether another attempt may start right now, per the last attempt's remediation plan. Allowed when there is no plan (nothing failed yet).</summary>
        public RetryDecision CurrentRetryDecision => _lastRemediationPlan?.retryDecision ?? RetryDecision.Allowed;
        /// <summary>See <see cref="TryRetry"/> — false when the policy's maxAttempts was reached, or remediation is required but not yet <see cref="AcknowledgeRemediation"/>d.</summary>
        public bool CanRetry => CurrentRetryDecision != RetryDecision.Exhausted &&
                                 (CurrentRetryDecision != RetryDecision.RequiresRemediationFirst || _remediationAcknowledged);
    }
}
