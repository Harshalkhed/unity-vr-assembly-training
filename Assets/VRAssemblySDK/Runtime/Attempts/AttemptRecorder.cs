using System;
using System.IO;
using UnityEngine;
using VRAssemblySDK.Core;

namespace VRAssemblySDK.Attempts
{
    /// <summary>
    /// Turns one <see cref="AssemblySessionManager"/>'s events into an <see cref="AttemptLog"/>. It is a pure consumer:
    /// it observes authoritative session state and never drives it.
    ///
    /// One attempt = one run. It starts on <c>OnSessionBegan</c>, ends <see cref="AttemptOutcome.Completed"/> on
    /// <c>OnSessionCompleted</c>, and ends <see cref="AttemptOutcome.Abandoned"/> when the session is reset or this
    /// component is disabled mid-run (a reset then starts the next attempt). Events produced while a reset is
    /// tearing the scene down are not the learner's actions and are not recorded.
    ///
    /// Files: <c>persistentDataPath/&lt;folder&gt;/&lt;attemptID&gt;.jsonl</c> (see <see cref="AttemptRecord"/>).
    /// </summary>
    [DisallowMultipleComponent]
    public class AttemptRecorder : MonoBehaviour
    {
        [SerializeField] private AssemblySessionManager _session;
        [SerializeField] private AttemptMode _mode = AttemptMode.Practice;
        [Tooltip("Opaque learner reference from the host/LMS adapter. Leave empty for local/anonymous use.")]
        [SerializeField] private string _learnerRef;
        [Tooltip("Sub-folder under Application.persistentDataPath.")]
        [SerializeField] private string _folder = "VRAssemblySDK/Attempts";

        /// <summary>The attempt in progress, or the last finished one. Null before the first session begins.</summary>
        public AttemptLog Current { get; private set; }

        /// <summary>True while any recorded line has not been durably written — surface this to the learner/instructor in assessments.</summary>
        public bool SyncFailed => Current != null && Current.SyncFailed;

        /// <summary>Raised when the current attempt's sync state changes (true = failing).</summary>
        public event Action<bool> OnSyncStateChanged;

        /// <summary>Replaces where lines are written (cloud/LMS adapter, tests). Takes effect from the next attempt.</summary>
        public IAttemptSink SinkOverride { get; set; }

        public AttemptMode Mode { get => _mode; set => _mode = value; }
        public string LearnerRef { get => _learnerRef; set => _learnerRef = value; }
        /// <summary>Sub-folder under <see cref="Application.persistentDataPath"/> this recorder writes attempt files to — read by anything that needs to find them later (e.g. a learner-record/certification view).</summary>
        public string Folder => _folder;

        private void Awake()
        {
            if (_session == null) _session = FindAnyObjectByType<AssemblySessionManager>();
        }

        private void OnEnable()
        {
            if (_session == null) return;
            _session.OnSessionBegan += HandleBegan;
            _session.OnSessionReset += HandleReset;
            _session.OnSessionCompleted += HandleCompleted;
            _session.OnStepAdvanced += HandleStepAdvanced;
            _session.OnPartSnappedToSocket += HandleSnapped;
            _session.OnPartRemovedFromSocket += HandleRemoved;
            _session.OnPartStaged += HandleStaged;
            _session.OnPartUnstaged += HandleUnstaged;
            _session.OnSafetyGateConfirmed += HandleGateConfirmed;
            _session.OnForbiddenActionAttempted += HandleForbidden;
            _session.OnActionReported += HandleActionReported;
        }

        private void OnDisable()
        {
            if (_session != null)
            {
                _session.OnSessionBegan -= HandleBegan;
                _session.OnSessionReset -= HandleReset;
                _session.OnSessionCompleted -= HandleCompleted;
                _session.OnStepAdvanced -= HandleStepAdvanced;
                _session.OnPartSnappedToSocket -= HandleSnapped;
                _session.OnPartRemovedFromSocket -= HandleRemoved;
                _session.OnPartStaged -= HandleStaged;
                _session.OnPartUnstaged -= HandleUnstaged;
                _session.OnSafetyGateConfirmed -= HandleGateConfirmed;
                _session.OnForbiddenActionAttempted -= HandleForbidden;
                _session.OnActionReported -= HandleActionReported;
            }
            End(AttemptEventType.Abandoned, "recorder disabled");
        }

        /// <summary>Retries any unsent lines now (e.g. after connectivity returns). True when everything is stored.</summary>
        public bool Flush() => Current == null || Current.Flush();

        // ── Session → events ──────────────────────────────────────────────

        private void HandleBegan()
        {
            End(AttemptEventType.Abandoned, "new session began");   // defensive: BeginSession without a preceding reset

            var header = new AttemptRecord
            {
                mode = _mode,
                learnerRef = _learnerRef,
                device = SystemInfo.deviceModel,
                assemblyID = _session.Definition != null ? _session.Definition.assemblyID : null,
                sopVersion = _session.Definition != null && _session.Definition.sop != null ? _session.Definition.sop.VersionLabel : null,
                contentRef = _session.ContentReference,
            };

            if (_mode == AttemptMode.Assessment && string.IsNullOrEmpty(header.contentRef))
                SDKLog.Error("[VRAssemblySDK] AttemptRecorder: this is an ASSESSMENT attempt but the scene has no valid content manifest — " +
                             "the record is unpinned and is not valid assessment evidence. " + (_session.ContentProblem ?? ""), this);

            header.attemptID = Guid.NewGuid().ToString("N");   // assigned here so the file can be named after it
            var sink = SinkOverride ?? new JsonLinesFileSink(Path.Combine(Application.persistentDataPath, _folder, header.attemptID + ".jsonl"));

            Current = new AttemptLog(header, sink);
            Current.OnSyncStateChanged += RelaySyncState;
            if (Current.SyncFailed) RelaySyncState(true);   // the header write already failed, before anyone could subscribe

            Add(AttemptEventType.Started);
        }

        private void HandleReset() => End(AttemptEventType.Abandoned, "session reset");

        private void HandleCompleted() => End(AttemptEventType.Completed, null);

        private void HandleStepAdvanced(int completedStep, int nextStep, bool assemblyComplete) =>
            Add(AttemptEventType.StepCompleted, stepIndex: completedStep, detail: assemblyComplete ? "last step" : null);

        private void HandleSnapped(string partID, string socketID) => Add(AttemptEventType.PartInstalled, partID, socketID);
        private void HandleRemoved(string partID) => Add(AttemptEventType.PartRemoved, partID);
        private void HandleStaged(string partID) => Add(AttemptEventType.PartStaged, partID);
        private void HandleUnstaged(string partID) => Add(AttemptEventType.PartUnstaged, partID);
        private void HandleGateConfirmed(string gateID) => Add(AttemptEventType.SafetyGateConfirmed, detail: gateID);
        private void HandleForbidden(string partID, string stepID, bool isCritical) =>
            Add(AttemptEventType.SafetyViolation, partID, detail: isCritical ? "critical" : "warning");
        private void HandleActionReported(string actionID, string targetID, float value) =>
            Add(AttemptEventType.ActionReported, targetID, actionID, detail: value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));

        // ── Helpers ───────────────────────────────────────────────────────

        private void End(AttemptEventType type, string detail)
        {
            if (Current == null || Current.IsClosed) return;
            Add(type, detail: detail);
        }

        private void Add(AttemptEventType type, string partID = null, string socketID = null, int? stepIndex = null, string detail = null)
        {
            if (Current == null || Current.IsClosed) return;
            if (_session != null && _session.IsResetting && type != AttemptEventType.Abandoned) return;   // reset teardown is not learner action

            int index = stepIndex ?? (_session != null ? _session.CurrentStepIndex : 0);
            var steps = _session != null && _session.Definition != null ? _session.Definition.steps : null;
            var step = steps != null && index >= 0 && index < steps.Count ? steps[index] : null;

            Current.Append(new AttemptEvent
            {
                type = type,
                t = _session != null ? _session.ElapsedSeconds : 0f,
                stepIndex = index,
                stepID = step?.ResolvedStepID,
                sopStepID = step?.sopStepID,
                partID = partID,
                socketID = socketID,
                detail = detail,
            });
        }

        private void RelaySyncState(bool failed)
        {
            if (failed) SDKLog.Warn($"[VRAssemblySDK] AttemptRecorder: attempt {Current?.Record.attemptID} could not be written durably — " +
                                    $"{Current?.UnsentCount} line(s) held in memory and retried.", this);
            OnSyncStateChanged?.Invoke(failed);
        }
    }
}
