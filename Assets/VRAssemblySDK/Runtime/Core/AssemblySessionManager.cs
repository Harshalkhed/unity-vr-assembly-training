using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using VRAssemblySDK.Events;
using VRAssemblySDK.Interfaces;
using VRAssemblySDK.StateMachine;
using VRAssemblySDK.Validation;

namespace VRAssemblySDK.Core
{
    /// <summary>
    /// Central runtime orchestrator for a single assembly session.
    ///
    /// Responsibilities:
    ///   - Owns the active AssemblyDefinition and step cursor
    ///   - Listens to socket snap events; advances the step sequence
    ///   - Gates socket availability based on prerequisites
    ///   - Raises event-channel payloads consumed by UI, training hooks, etc.
    ///   - Does NOT touch XR interactions or visuals directly
    ///
    /// One instance per active assembly in the scene.
    /// </summary>
    public class AssemblySessionManager : MonoBehaviour
    {
        // ── Inspector wiring ─────────────────────────────────────────────

        [Header("Assembly")]
        [SerializeField] private AssemblyDefinition _definition;

        [Tooltip("The sealed content manifest for this assembly (written by 'VR Assembly SDK > Content > Build Content Manifest'). " +
                 "Its reference is stamped on every session record so an attempt names the exact content it ran against.")]
        [SerializeField] private TextAsset _contentManifest;

        [Header("Event Channels")]
        [SerializeField] private AssemblyEventRegistry _events;

        [Header("Debug")]
        [SerializeField] private bool _logSteps = false;

        // ── Runtime state ────────────────────────────────────────────────

        private int _currentStepIndex = 0;
        private float _elapsedSeconds = 0f;
        private bool _isRunning = false;
        private bool _isComplete = false;

        // Set when the assigned AssemblyDefinition fails AssemblyDefinitionValidator
        // (missing/duplicate/unknown-reference data). Session start is blocked until
        // the asset is fixed — see Acceptance Criteria G in PHASE1_VALIDATION_SLICE.md.
        private bool _definitionInvalid = false;

        // Part ID → snapped socket ID
        private readonly Dictionary<string, string> _snappedParts = new();

        // Cached socket components indexed by socket ID for O(1) gate updates
        private Dictionary<string, AssemblySocket> _socketRegistry = new();
        private readonly Dictionary<string, AssemblySocket> _socketByPartID = new();

        // Tray/table slots (SocketRole.Staging): where a REMOVED part is parked. Kept apart
        // from _socketByPartID so a slot never masquerades as the part's install position.
        private readonly Dictionary<string, AssemblySocket> _stagingByPartID = new();
        private readonly HashSet<string> _stagedParts = new();

        // Safety gates confirmed so far THIS attempt (PRD 6.4: safety rules as runtime-validatable conditions).
        private readonly HashSet<string> _confirmedGates = new();

        // Latest/accumulated reported value per Operate/UseTool/Inspect/Confirm target (STEP_MODEL_GENERALIZATION_PLAN.md).
        private readonly Dictionary<string, float> _actionValues = new();
        // When the current step became current — what a Wait step measures against.
        private float _currentStepEnteredAt;

        // Step-order walk for THIS session, built once per BeginSession. A COPY, sorted by stepIndex — the
        // ScriptableObject's own steps list is never reordered at runtime (CLAUDE.md: don't mutate published
        // content; the Editor would see a reordered asset otherwise).
        private List<AssemblyStepData> _orderedSteps;

        [Header("Reset verification")]
        [Tooltip("After ResetSession, log any part that did not return to its starting pose.")]
        [SerializeField] private bool _verifyReset = true;
        [SerializeField, Min(0.005f)] private float _resetToleranceMetres = 0.02f;

        // ── Public API ───────────────────────────────────────────────────

        public AssemblyDefinition Definition => _definition;
        public int CurrentStepIndex => _currentStepIndex;
        public bool IsComplete => _isComplete;
        public float ElapsedSeconds => _elapsedSeconds;

        /// <summary>Reference of the pinned content ('Assembly_001#3fa9c2d41b7e'), or null when no valid sealed manifest is assigned.</summary>
        public string ContentReference => _manifest?.Reference;

        /// <summary>Why <see cref="ContentReference"/> is null (or a warning about it), for UI/diagnostics. Null when all is well.</summary>
        public string ContentProblem { get; private set; }

        private Content.ContentManifest _manifest;

        /// <summary>Writes the identity of this session's content onto a record (call wherever a record is created, before saving).</summary>
        public void StampRecord(AssemblySessionData record)
        {
            if (record == null) return;
            if (_definition != null) record.assemblyID = _definition.assemblyID;
            record.sopVersion = _definition != null && _definition.sop != null ? _definition.sop.VersionLabel : null;
            record.contentRef = ContentReference;
        }

        /// <summary>
        /// Can a record be restored into THIS content? A record pinned to different content must not be replayed here
        /// (its steps/parts may mean something else); an unpinned legacy record is allowed with a reason to warn about.
        /// </summary>
        public bool CanRestore(AssemblySessionData record, out string reason)
        {
            reason = null;
            if (record == null) { reason = "no record"; return false; }
            if (string.IsNullOrEmpty(record.contentRef))
            {
                reason = "record has no content reference (saved before content pinning) — restoring unverified";
                return true;
            }
            if (ContentReference == null)
            {
                reason = $"record is pinned to {record.contentRef} but this scene has no valid content manifest assigned";
                return false;
            }
            if (record.contentRef != ContentReference)
            {
                reason = $"record is pinned to {record.contentRef} but this scene is {ContentReference}";
                return false;
            }
            return true;
        }

        private void LoadManifest()
        {
            _manifest = null;
            ContentProblem = null;
            if (_contentManifest == null) { ContentProblem = "no content manifest assigned — session records will be unpinned"; return; }

            var m = Content.ContentManifest.FromJson(_contentManifest.text);
            if (m == null) { ContentProblem = $"content manifest '{_contentManifest.name}' is unreadable"; return; }

            foreach (var issue in m.Validate())
                if (issue.Severity == ValidationSeverity.Error) { ContentProblem = $"content manifest '{_contentManifest.name}' is invalid: {issue.Message}"; return; }
            _manifest = m;
        }

        // ── C# events (instance-level, no event-channel asset required) ──
        // These fire alongside the event-channel payloads and exist so sibling
        // systems (SequentialAssemblyController, UI) can subscribe directly
        // without needing an AssemblyEventRegistry asset wired in the Inspector.

        /// <summary>Raised after a step completes. (completedStep, nextStep or -1, isAssemblyComplete)</summary>
        public event Action<int, int, bool> OnStepAdvanced;

        /// <summary>Raised once when the whole assembly completes (ordered AND free mode).</summary>
        public event Action OnSessionCompleted;

        /// <summary>
        /// Raised during <see cref="ResetSession"/>, after sockets are reset but
        /// before the new session begins. Subscribers should rebuild any derived
        /// state (e.g. prerequisite graphs) here so the subsequent socket-gate
        /// refresh sees fresh data.
        /// </summary>
        public event Action OnSessionReset;

        /// <summary>
        /// Raised at the END of <see cref="BeginSession"/> — parts are seated, the first step is armed and
        /// sockets are gated. Guides use it to (re)build once the starting state has settled, whatever the
        /// script start order was.
        /// </summary>
        public event Action OnSessionBegan;

        /// <summary>A part was seated in an install socket (partID, socketID). Raised for every accepted snap, before the step is evaluated.</summary>
        public event Action<string, string> OnPartSnappedToSocket;

        /// <summary>A safety gate was confirmed (gateID). See <see cref="ConfirmGate"/>.</summary>
        public event Action<string> OnSafetyGateConfirmed;

        /// <summary>
        /// A part was acted on while forbidden by the current step (partID, stepID, isCritical). Sockets for a
        /// forbidden part are kept disabled by <see cref="RefreshSocketGates"/>; this also fires as a backstop for
        /// any part placed by code that bypasses socket gating (e.g. <c>startAssembled</c>, direct AcceptPart calls).
        /// </summary>
        public event Action<string, string, bool> OnForbiddenActionAttempted;

        /// <summary>An accepted ReportAction (actionID, targetID, value) — see <see cref="ReportAction"/>.</summary>
        public event Action<string, string, float> OnActionReported;

        /// <summary>A part left its install socket (partID). Raised for every removal, in any step.</summary>
        public event Action<string> OnPartRemovedFromSocket;

        /// <summary>A removed part was parked in its tray/table slot (partID).</summary>
        public event Action<string> OnPartStaged;

        /// <summary>A parked part was picked back up off its tray/table slot (partID).</summary>
        public event Action<string> OnPartUnstaged;

        /// <summary>
        /// Optional extra gate consulted for every socket during
        /// <see cref="RefreshSocketGates"/>. Return false to keep a socket disabled
        /// even when the current step would allow it. Used by
        /// SequentialAssemblyController for prerequisite-based gating so there is
        /// exactly ONE writer of <c>AssemblySocket.SetEnabled</c> in the SDK.
        /// </summary>
        public Func<string, bool> AdditionalSocketGate;

        /// <summary>
        /// Re-runs socket gating on demand. Call after external gate conditions
        /// change (e.g. a prerequisite is satisfied).
        /// </summary>
        public void RequestSocketGateRefresh() => RefreshSocketGates();

        // ── Unity lifecycle ──────────────────────────────────────────────

        private void Awake()
        {
            LoadManifest();
            if (ContentProblem != null)
            {
                if (_contentManifest == null) SDKLog.Info($"[VRAssemblySDK] AssemblySessionManager: {ContentProblem}.", this);
                else SDKLog.Warn($"[VRAssemblySDK] AssemblySessionManager: {ContentProblem}.", this);
            }

            if (_definition == null)
            {
                SDKLog.Warn("[VRAssemblySDK] AssemblySessionManager: no AssemblyDefinition assigned. " +
                            "Assign the asset generated by the Assembly Setup Wizard " +
                            "(<OutputFolder>/<AssemblyID>/<AssemblyID>.asset) in the Inspector. " +
                            "Session tracking is disabled until then.", this);
                return;
            }

            var validation = AssemblyDefinitionValidator.Validate(_definition);
            LogValidationIssues(validation);
            if (!validation.IsValid)
            {
                _definitionInvalid = true;
                SDKLog.Error($"[VRAssemblySDK] AssemblySessionManager: AssemblyDefinition " +
                             $"'{_definition.assemblyID}' failed validation — see errors above. " +
                             "Session tracking is disabled until the asset is fixed.", this);
                return;
            }

            _definition.BuildLookups();
            BuildSocketRegistry();
        }

        private static void LogValidationIssues(ValidationResult result)
        {
            if (result.Issues == null) return;
            foreach (var issue in result.Issues)
            {
                switch (issue.Severity)
                {
                    case ValidationSeverity.Error:
                        SDKLog.Error($"[VRAssemblySDK] {issue.Message}", issue.Context);
                        break;
                    case ValidationSeverity.Warning:
                        SDKLog.Warn($"[VRAssemblySDK] {issue.Message}", issue.Context);
                        break;
                    default:
                        SDKLog.Info($"[VRAssemblySDK] {issue.Message}", issue.Context);
                        break;
                }
            }
        }

        private void Start()
        {
            BeginSession();
        }

        private void Update()
        {
            if (!_isRunning || _isComplete) return;
            _elapsedSeconds += Time.deltaTime;

            // Wait steps complete on the clock alone — nothing else drives TryAdvanceStep for them.
            if (CurrentStep?.stepKind == StepKind.Wait) TryAdvanceStep();
        }

        // ── Session control ──────────────────────────────────────────────

        public void BeginSession()
        {
            // Without a definition (or with one that failed validation) there is
            // no session to run. Awake already warned; stay inert instead of
            // NRE-ing or operating on malformed data in RefreshSocketGates.
            if (_definition == null || _definitionInvalid) return;

            _currentStepIndex = 0;
            _elapsedSeconds   = 0f;
            _isRunning        = true;
            _isComplete       = false;
            _snappedParts.Clear();
            _stagedParts.Clear();
            _confirmedGates.Clear();
            _actionValues.Clear();

            // Honor the stepIndex FIELD, not just array order. Users reorder a procedure by editing stepIndex on
            // each step; without this sort the engine would walk stored array order and ignore those edits. Sorted
            // into OUR OWN list — never the asset's — so the authored asset is never reordered by playing it.
            _orderedSteps = _definition.steps != null
                ? new List<AssemblyStepData>(_definition.steps).OrderBy(s => s?.stepIndex ?? int.MaxValue).ToList()
                : null;

            // Maintenance procedures start with everything already in place.
            if (_definition.startAssembled)
                PreAssembleAll();

            ConfigureCurrentStep();
            RefreshSocketGates();

            if (_logSteps)
                SDKLog.Info($"[VRAssemblySDK] Session started: {_definition.assemblyID}");

            OnSessionBegan?.Invoke();
        }

        /// <summary>
        /// Seats every part into its socket SILENTLY (no step advancement, no
        /// snap events): exact pose, parented, kinematic, locked. This is the
        /// starting state of a maintenance procedure — the trainee's first task
        /// is taking things OUT.
        /// </summary>
        private void PreAssembleAll()
        {
            var parts = FindObjectsByType<AssemblablePart>(FindObjectsSortMode.None);
            foreach (var part in parts)
            {
                if (string.IsNullOrEmpty(part.PartID)) continue;
                if (!_socketByPartID.TryGetValue(part.PartID, out var socket)) continue;
                if (socket.IsOccupied) continue;

                socket.SeatSilently(part);
                _snappedParts[part.PartID] = socket.SocketID;
            }

            if (_logSteps)
                SDKLog.Info($"[VRAssemblySDK] Pre-assembled {_snappedParts.Count} part(s).");
        }

        /// <summary>
        /// Per-step setup, run at session start and on every advance:
        /// Remove steps arm their target parts for extraction (unlock + grab);
        /// Install steps need nothing beyond socket gating.
        /// </summary>
        private void ConfigureCurrentStep()
        {
            _currentStepEnteredAt = _elapsedSeconds;   // Wait steps measure from here, regardless of mode/kind

            if (_definition.mode == AssemblyMode.Free) return;
            if (_orderedSteps == null || _currentStepIndex >= _orderedSteps.Count) return;

            var step = _orderedSteps[_currentStepIndex];
            if (step.action != StepAction.Remove || step.requiredPartIDs == null) return;

            foreach (var partID in step.requiredPartIDs)
            {
                if (_socketByPartID.TryGetValue(partID, out var socket))
                {
                    socket.PrepareForRemoval();
                    if (_logSteps)
                        SDKLog.Info($"[VRAssemblySDK] Armed '{partID}' for removal " +
                                    $"(socket '{socket.SocketID}', occupied={socket.IsOccupied}).");
                }
                else if (_logSteps)
                {
                    SDKLog.Warn($"[VRAssemblySDK] Remove step targets '{partID}' but no socket " +
                                $"accepts it (SocketData.acceptsPartID). Part can't be armed — " +
                                $"check the socket's acceptsPartID matches the part ID.", this);
                }
            }
        }

        // ── Reset participants ───────────────────────────────────────────

        private readonly List<ISessionResettable> _resettables = new();

        /// <summary>
        /// Components that hold per-attempt state (occupancy, error tallies, attempt timers, a carried
        /// part…) and are reset together with the session. Shown in the Assembly Graph window.
        /// </summary>
        public IReadOnlyList<ISessionResettable> ResetParticipants => _resettables;

        public void RegisterResettable(ISessionResettable participant)
        {
            if (participant != null && !_resettables.Contains(participant)) _resettables.Add(participant);
        }

        public void UnregisterResettable(ISessionResettable participant) => _resettables.Remove(participant);

        /// <summary>What the last <see cref="ResetSession"/> did and whether it fully succeeded.</summary>
        public sealed class ResetSummary
        {
            public int Sockets, Parts, Participants;
            public readonly List<string> Failures = new();          // a step threw — the rest still ran
            public readonly List<ValidationIssue> Findings = new(); // post-reset audit (filled a few physics steps later)
            public bool Verified;                                   // audit has run
            public bool Clean => Failures.Count == 0 && Findings.TrueForAll(f => f.Severity != ValidationSeverity.Error);
        }

        public ResetSummary LastReset { get; private set; }
        public bool IsResetting { get; private set; }

        /// <summary>Raised after a reset has fully completed (parts restored, session restarted).</summary>
        public event Action OnSessionResetCompleted;

        /// <summary>
        /// Returns the whole attempt to its starting condition, in a fixed order:
        /// 1) sockets release + drop XRI holds, 2) every part back to its authored parent/pose/scale/
        /// visibility, 3) registered participants reset, 4) <see cref="OnSessionReset"/> subscribers,
        /// 5) the session restarts. Each step is isolated — one failure is logged and reported in
        /// <see cref="LastReset"/> but never leaves the remaining components stale.
        /// </summary>
        public void ResetSession()
        {
            if (IsResetting) return;   // a participant must not be able to start a nested reset
            IsResetting = true;

            var summary = new ResetSummary();
            AssemblablePart[] parts = System.Array.Empty<AssemblablePart>();
            try
            {
                // 1. Sockets first: release occupants and any XRI selection.
                foreach (var socket in _socketRegistry.Values)
                {
                    summary.Sockets++;
                    Guard($"socket '{socket.SocketID}'", socket.ResetSocket, summary);
                }

                // 2. Every part back to where it began — socket release alone only clears
                //    occupancy, it does not restore position, scale or visibility (Scenario E).
                parts = FindObjectsByType<AssemblablePart>(FindObjectsSortMode.None);
                foreach (var part in parts)
                {
                    summary.Parts++;
                    Guard($"part '{part.PartID}'", part.ResetPart, summary);
                }

                // 3. Components with per-attempt state.
                foreach (var participant in _resettables.ToArray())
                {
                    summary.Participants++;
                    Guard(participant.GetType().Name, participant.ResetForSession, summary);
                }

                // 4. Dependent systems rebuild derived state BEFORE BeginSession refreshes
                //    socket gates, so gating sees fresh data. Isolated per subscriber.
                if (OnSessionReset != null)
                    foreach (Action handler in OnSessionReset.GetInvocationList())
                        Guard($"OnSessionReset subscriber {handler.Target?.GetType().Name}", handler, summary);

                // 5. New attempt.
                BeginSession();

                // Flush every transform write above to the physics scene once, so colliders
                // don't act on stale poses on the next step.
                UnityEngine.Physics.SyncTransforms();
            }
            finally
            {
                IsResetting = false;
            }

            LastReset = summary;
            foreach (var failure in summary.Failures)
                SDKLog.Error($"[VRAssemblySDK] Reset step failed — {failure}", this);

            OnSessionResetCompleted?.Invoke();

            if (_verifyReset && Application.isPlaying) StartCoroutine(VerifyResetRoutine(parts, summary));
        }

        private static void Guard(string what, Action step, ResetSummary summary)
        {
            try { step(); }
            catch (Exception e) { summary.Failures.Add($"{what}: {e.GetType().Name}: {e.Message}"); }
        }

        /// <summary>
        /// Post-reset audit, a few physics steps later (after parts have been handed back to physics):
        /// names every part that is displaced, rescaled, deactivated, hidden or still jointed, so
        /// "objects vanished/scattered after reset" becomes a specific part and cause in the console.
        /// </summary>
        private System.Collections.IEnumerator VerifyResetRoutine(AssemblablePart[] parts, ResetSummary summary)
        {
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();

            AssemblyResetAudit.CheckParts(parts, _resetToleranceMetres, summary.Findings);
            summary.Verified = true;

            foreach (var finding in summary.Findings)
                if (finding.Severity != ValidationSeverity.Info)
                    SDKLog.Warn($"[VRAssemblySDK] Reset: {finding.Message}", finding.Context);

            if (summary.Clean && _logSteps)
                SDKLog.Info($"[VRAssemblySDK] Reset verified: {summary.Parts} part(s), {summary.Sockets} socket(s), " +
                            $"{summary.Participants} participant(s) restored.");
        }

        // ── Called by AssemblySocket when a part snaps in ────────────────

        /// <summary>
        /// Called by AssemblySocket.AcceptPart() after a successful snap.
        /// </summary>
        public void NotifyPartSnapped(string partID, string socketID)
        {
            if (_definition == null) return;  // no session — sockets may still snap standalone
            if (_isComplete) return;
            if (_snappedParts.ContainsKey(partID)) return; // guard double-fire

            CheckForbidden(partID, "installed");
            _snappedParts[partID] = socketID;

            // Raise raw snap event
            _events?.onPartSnapped?.Raise(new PartSnappedPayload
            {
                PartID     = partID,
                SocketID   = socketID,
                StepIndex  = _currentStepIndex
            });

            if (_logSteps)
                SDKLog.Info($"[VRAssemblySDK] Part snapped: {partID} → {socketID}");

            OnPartSnappedToSocket?.Invoke(partID, socketID);

            TryAdvanceStep();
        }

        // ── Step advancement ─────────────────────────────────────────────

        /// <summary>
        /// Called by AssemblySocket.ReleasePart whenever a seated part leaves its
        /// socket. During a Remove step this is the trainee's progress; at any
        /// other time it simply keeps the snapped-set accurate (so the part can
        /// be re-installed and re-counted later).
        /// </summary>
        public void NotifyPartRemoved(string partID, string socketID)
        {
            if (_definition == null) return;
            if (!_snappedParts.ContainsKey(partID)) return;

            CheckForbidden(partID, "removed");
            _snappedParts.Remove(partID);

            if (_logSteps)
                SDKLog.Info($"[VRAssemblySDK] Part removed: {partID} ← {socketID}");

            _events?.onPartRemoved?.Raise(new PartRemovedPayload
            {
                PartID   = partID,
                SocketID = socketID
            });
            OnPartRemovedFromSocket?.Invoke(partID);

            if (_isComplete) return;
            TryAdvanceStep();
        }

        // ── Tray / table staging ─────────────────────────────────────────

        /// <summary>
        /// Called by a staging AssemblySocket when a removed part is parked in its
        /// tray/table slot. Completes a <c>stageOnTray</c> Remove step once every
        /// required part is both out of its socket AND on the tray.
        /// </summary>
        public void NotifyPartStaged(string partID, string socketID)
        {
            if (_definition == null || _isComplete) return;
            if (!_stagedParts.Add(partID)) return;   // guard double-fire

            if (_logSteps)
                SDKLog.Info($"[VRAssemblySDK] Part staged: {partID} → {socketID}");

            OnPartStaged?.Invoke(partID);

            TryAdvanceStep();
        }

        /// <summary>Called when a parked part is picked back up off its tray slot.</summary>
        public void NotifyPartUnstaged(string partID, string socketID)
        {
            if (_definition == null) return;
            if (!_stagedParts.Remove(partID)) return;

            if (_logSteps)
                SDKLog.Info($"[VRAssemblySDK] Part unstaged: {partID} ← {socketID}");

            OnPartUnstaged?.Invoke(partID);
        }

        /// <summary>True while the part is parked in a tray/table slot.</summary>
        public bool IsPartStaged(string partID) => _stagedParts.Contains(partID);

        // ── Safety gates ──────────────────────────────────────────────────

        /// <summary>The step the session is currently waiting on (Ordered mode), or null (Free mode / assembly complete).</summary>
        private AssemblyStepData CurrentStep =>
            _definition != null && _definition.mode == AssemblyMode.Ordered &&
            _orderedSteps != null && _currentStepIndex < _orderedSteps.Count
                ? _orderedSteps[_currentStepIndex] : null;

        public bool IsGateConfirmed(string gateID) => _confirmedGates.Contains(gateID);

        private static bool GatesSatisfied(AssemblyStepData step, HashSet<string> confirmed) =>
            step?.requiredGateIDs == null || step.requiredGateIDs.TrueForAll(g => string.IsNullOrEmpty(g) || confirmed.Contains(g));

        /// <summary>
        /// Confirms a safety precondition by ID (PPE donned, lock-out applied, tool in hand…) — call this from
        /// whatever UI or adapter gathers that confirmation. Unlocks any step whose <c>requiredGateIDs</c> are now
        /// all satisfied. Confirming an ID no step requires is harmless (e.g. confirmed ahead of time).
        /// </summary>
        public void ConfirmGate(string gateID)
        {
            if (string.IsNullOrEmpty(gateID) || !_confirmedGates.Add(gateID)) return;

            if (_logSteps) SDKLog.Info($"[VRAssemblySDK] Safety gate confirmed: {gateID}");
            OnSafetyGateConfirmed?.Invoke(gateID);

            if (_definition != null && !_definitionInvalid) RefreshSocketGates();
        }

        /// <summary>Finds the tray/table slot that accepts <paramref name="partID"/> (for guide ghosts).</summary>
        public bool TryGetStagingSocketForPart(string partID, out AssemblySocket socket)
            => _stagingByPartID.TryGetValue(partID, out socket);

        // ── Non-part actions (Operate / UseTool / Inspect / Confirm) ────────

        /// <summary>One reported measurement, for <see cref="ReportAction"/>.</summary>
        public readonly struct ActionReport
        {
            /// <summary>Stable id of the reporting source, e.g. "Valve_Intake", "Wrench_01". Not matched against anything; carried through to the attempt trail for context.</summary>
            public readonly string ActionID;
            /// <summary>What was acted on — matched against the current step's <c>criterion.targetID</c>. A report for any other target is ignored.</summary>
            public readonly string TargetID;
            /// <summary>The measured value (angle, torque, turn count, or 0/1 for inspect/confirm).</summary>
            public readonly float Value;

            public ActionReport(string actionID, string targetID, float value)
            { ActionID = actionID; TargetID = targetID; Value = value; }
        }

        /// <summary>
        /// Single entry point for every step that isn't part-placement (STEP_MODEL_GENERALIZATION_PLAN.md stage 2):
        /// a door hinge, a screw/wrench controller, an "I confirm" UI button — anything — calls this instead of
        /// running its own step machine, exactly as <see cref="AssemblySocket"/> already calls
        /// <see cref="NotifyPartSnapped"/> for part placement. Ignored (no-op, no event) when there is no session,
        /// the current step isn't one of Operate/UseTool/Inspect/Confirm, the report targets something other than
        /// this step's target, or this step's safety gates aren't yet confirmed.
        /// </summary>
        public void ReportAction(ActionReport report)
        {
            if (_definition == null || _isComplete) return;

            var step = CurrentStep;
            if (step == null || step.stepKind is StepKind.PartPlacement or StepKind.Wait) return;
            if (step.criterion == null || report.TargetID != step.criterion.targetID) return;
            if (!GatesSatisfied(step, _confirmedGates)) return;   // precondition not yet met — not this step's turn

            _actionValues[report.TargetID] = step.criterion.accumulate
                ? _actionValues.GetValueOrDefault(report.TargetID) + report.Value
                : report.Value;

            if (_logSteps)
                SDKLog.Info($"[VRAssemblySDK] Action reported: {report.ActionID} → {report.TargetID} = {report.Value} " +
                            $"(now {_actionValues[report.TargetID]}).");

            OnActionReported?.Invoke(report.ActionID, report.TargetID, report.Value);
            TryAdvanceStep();
        }

        private static bool CriterionSatisfied(ActionCriterion c, float value)
        {
            if (c == null) return false;
            return c.comparison switch
            {
                Comparison.AtLeast => value >= c.requiredValue - c.tolerance,
                Comparison.AtMost  => value <= c.requiredValue + c.tolerance,
                Comparison.Equals  => Mathf.Abs(value - c.requiredValue) <= c.tolerance,
                Comparison.InRange => value >= c.requiredValue - c.tolerance && value <= c.requiredValueMax + c.tolerance,
                _ => false,
            };
        }

        private void TryAdvanceStep()
        {
            if (_definition.mode == AssemblyMode.Free)
            {
                CheckFreeAssemblyCompletion();
                return;
            }

            if (_orderedSteps == null || _currentStepIndex >= _orderedSteps.Count) return;

            var step = _orderedSteps[_currentStepIndex];
            bool stepComplete;

            switch (step.stepKind)
            {
                case StepKind.Wait:
                    stepComplete = _elapsedSeconds - _currentStepEnteredAt >= step.waitSeconds;
                    break;

                case StepKind.PartPlacement:
                    stepComplete = true;
                    foreach (var requiredPartID in step.requiredPartIDs)
                    {
                        // Install: complete when every part IS in the snapped set.
                        // Remove:  complete when every part is NOT in the snapped set.
                        bool snapped = _snappedParts.ContainsKey(requiredPartID);
                        bool satisfied = step.action == StepAction.Remove
                            ? !snapped && (!step.stageOnTray || _stagedParts.Contains(requiredPartID))
                            : snapped;
                        if (!satisfied) { stepComplete = false; break; }
                    }
                    break;

                default:   // Operate / UseTool / Inspect / Confirm — driven by ReportAction, see CriterionSatisfied
                    stepComplete = step.criterion != null
                        && CriterionSatisfied(step.criterion, _actionValues.GetValueOrDefault(step.criterion.targetID));
                    break;
            }

            if (!stepComplete) return;

            int completedStep = _currentStepIndex;
            _currentStepIndex++;

            bool assemblyComplete = _currentStepIndex >= _orderedSteps.Count;

            _events?.onStepCompleted?.Raise(new StepCompletedPayload
            {
                StepIndex          = completedStep,
                NextStepIndex      = assemblyComplete ? -1 : _currentStepIndex,
                IsAssemblyComplete = assemblyComplete
            });

            OnStepAdvanced?.Invoke(completedStep,
                                   assemblyComplete ? -1 : _currentStepIndex,
                                   assemblyComplete);

            if (_logSteps)
                SDKLog.Info($"[VRAssemblySDK] Step {completedStep} complete. Next: {_currentStepIndex}");

            // Arm the next step (Remove steps unlock their targets), then re-gate.
            ConfigureCurrentStep();
            RefreshSocketGates();

            if (assemblyComplete)
                CompleteAssembly();
        }

        private void CheckFreeAssemblyCompletion()
        {
            foreach (var part in _definition.parts)
            {
                if (!_snappedParts.ContainsKey(part.partID)) return;
            }
            CompleteAssembly();
        }

        private void CompleteAssembly()
        {
            _isComplete = true;
            _isRunning  = false;

            // Drive each snapped part's state machine to Completed (only takes
            // effect for parts currently Locked — see AssemblablePart.MarkCompleted).
            foreach (var kvp in _snappedParts)
            {
                if (_socketRegistry.TryGetValue(kvp.Value, out var socket))
                    (socket.Occupant as AssemblablePart)?.MarkCompleted();
            }

            _events?.onAssemblyCompleted?.Raise(new AssemblyCompletedPayload
            {
                AssemblyID     = _definition.assemblyID,
                ElapsedSeconds = _elapsedSeconds,
                TotalSteps     = _definition.steps.Count
            });

            OnSessionCompleted?.Invoke();

            if (_logSteps)
                SDKLog.Info($"[VRAssemblySDK] Assembly complete! Time: {_elapsedSeconds:F1}s");
        }

        // ── Socket gating ─────────────────────────────────────────────────

        /// <summary>
        /// Enables sockets whose parts are available in the current step;
        /// disables all others (ordered mode). In free mode all sockets pass the
        /// step check. In BOTH modes the optional <see cref="AdditionalSocketGate"/>
        /// is consulted last, so prerequisite gating (SequentialAssemblyController)
        /// composes with step gating instead of fighting it.
        ///
        /// This method is the ONLY writer of AssemblySocket.SetEnabled during
        /// normal sequencing — external systems must contribute via
        /// <see cref="AdditionalSocketGate"/> + <see cref="RequestSocketGateRefresh"/>.
        /// </summary>
        private void RefreshSocketGates()
        {
            foreach (var socket in _socketRegistry.Values)
            {
                // Tray/table slots are never step-gated: a removed part must always have
                // somewhere to be parked, and be re-takeable, whatever step is current.
                if (socket.IsStaging) { socket.SetEnabled(true); continue; }

                // A socket HOLDING a part must never be gate-disabled — disabling
                // its interactor mid-occupancy can eject the occupant. Empty
                // sockets are the only ones step-gating applies to.
                if (socket.IsOccupied)
                {
                    socket.SetEnabled(true);
                    continue;
                }

                socket.SetEnabled(EvaluateSocketGate(socket.SocketID, socket.SocketData?.acceptsPartID));
            }
        }

        /// <summary>
        /// The pure decision <see cref="RefreshSocketGates"/> applies to one empty, non-staging socket: whether it
        /// should be enabled right now, given the current step, confirmed safety gates, and <see cref="AdditionalSocketGate"/>.
        /// Exposed as its own method so the data-driven logic (step/gate/forbidden-part rules) can be verified
        /// directly, independent of the XR Interaction Toolkit socket it ultimately drives.
        /// </summary>
        public bool EvaluateSocketGate(string socketID, string acceptsPartID)
        {
            bool freeMode = _definition.mode == AssemblyMode.Free;
            var currentStep = CurrentStep;

            bool stepAllows = freeMode
                || string.IsNullOrEmpty(acceptsPartID)
                || (currentStep != null && currentStep.requiredPartIDs.Contains(acceptsPartID));

            // A safety-gate step blocks EVERY part of that step, not just completion — the precondition blocks
            // entering the step (PRD 6.4). A part a step forbids stays locked regardless of mode; this is the
            // primary enforcement — NotifyPartSnapped/NotifyPartRemoved catch anything that still got in
            // (e.g. startAssembled).
            bool gatesOk = freeMode || GatesSatisfied(currentStep, _confirmedGates);
            bool forbidden = !freeMode && currentStep?.forbiddenPartIDs != null && currentStep.forbiddenPartIDs.Contains(acceptsPartID);

            bool extraAllows = AdditionalSocketGate?.Invoke(socketID) ?? true;

            return stepAllows && extraAllows && gatesOk && !forbidden;
        }

        /// <summary>Raises <see cref="OnForbiddenActionAttempted"/> and logs when <paramref name="partID"/> is on the current step's forbidden list.</summary>
        private void CheckForbidden(string partID, string verb)
        {
            var step = CurrentStep;
            if (step?.forbiddenPartIDs == null || !step.forbiddenPartIDs.Contains(partID)) return;

            string stepID = step.ResolvedStepID;
            if (step.isCritical) SDKLog.Error($"[VRAssemblySDK] CRITICAL safety violation: '{partID}' was {verb} during step '{stepID}', which forbids it.", this);
            else SDKLog.Warn($"[VRAssemblySDK] '{partID}' was {verb} during step '{stepID}', which forbids it.", this);

            OnForbiddenActionAttempted?.Invoke(partID, stepID, step.isCritical);
        }

        // ── Registry ─────────────────────────────────────────────────────

        private void BuildSocketRegistry()
        {
            _socketRegistry.Clear();
            _socketByPartID.Clear();
            _stagingByPartID.Clear();
            var sockets = FindObjectsByType<AssemblySocket>(FindObjectsSortMode.None);
            foreach (var s in sockets)
                RegisterSocket(s);   // fills BOTH the ID registry and the part→socket reverse map
        }

        /// <summary>
        /// Called by AssemblySocket.Awake() to self-register after late instantiation.
        /// </summary>
        public void RegisterSocket(AssemblySocket socket)
        {
            if (!string.IsNullOrEmpty(socket.SocketID))
                _socketRegistry[socket.SocketID] = socket;

            // Reverse map for step guidance: which socket accepts a given part.
            string acceptedPart = socket.SocketData != null ? socket.SocketData.acceptsPartID : null;
            if (!string.IsNullOrEmpty(acceptedPart))
            {
                if (socket.IsStaging) _stagingByPartID[acceptedPart] = socket;
                else                  _socketByPartID[acceptedPart]  = socket;
            }
        }

        /// <summary>True once the given part has been snapped this session.</summary>
        public bool IsPartSnapped(string partID) => _snappedParts.ContainsKey(partID);

        /// <summary>
        /// Finds the socket whose SocketData.acceptsPartID matches
        /// <paramref name="partID"/>. Used by AssemblyStepGuide to place
        /// persistent guide ghosts at each step's target location.
        /// </summary>
        public bool TryGetSocketForPart(string partID, out AssemblySocket socket)
            => _socketByPartID.TryGetValue(partID, out socket);
    }
}
