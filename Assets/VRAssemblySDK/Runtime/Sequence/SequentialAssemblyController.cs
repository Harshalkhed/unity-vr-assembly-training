using System;
using System.Collections.Generic;
using UnityEngine;
using VRAssemblySDK.Core;
using VRAssemblySDK.Events;

namespace VRAssemblySDK.Sequence
{
    /// <summary>
    /// Phase 3B — Sequential Assembly Controller
    ///
    /// Manages dependency-based assembly sequencing that goes beyond the step-index
    /// model in AssemblySessionManager. Supports:
    ///
    ///   - Part-level prerequisites (part B cannot be grabbed until part A is snapped).
    ///   - Dynamic socket activation (sockets appear/unlock as prerequisites are met).
    ///   - Assembly graph traversal (arbitrary DAG of dependencies, not just linear steps).
    ///   - Guided assembly hints (which part to grab next, with configurable delay).
    ///   - Error detection (wrong part attempted when not yet available).
    ///
    /// Architecture:
    ///   Works alongside AssemblySessionManager as a CONSUMER, never as a second
    ///   source of truth. AssemblySessionManager owns the step cursor, the snapped
    ///   set, completion state, and is the single writer of socket gates. This
    ///   controller contributes prerequisite gating through
    ///   AssemblySessionManager.AdditionalSocketGate and re-raises step events for
    ///   presentation systems (AssemblyFlowVisualizer, hints UI).
    ///
    /// Usage:
    ///   1. Assign an AssemblyDefinition (with prerequisitePartIDs populated on each AssemblyPartData).
    ///   2. Ensure all AssemblablePart components are in the scene.
    ///   3. Assign event channels to receive notifications.
    ///   4. At runtime, the controller enables/disables each part's grab (through its
    ///      interaction backend — XRI or Meta ISDK) and AssemblySocket based on the
    ///      current dependency graph state.
    /// </summary>
    public class SequentialAssemblyController : MonoBehaviour
    {
        // ── Inspector ─────────────────────────────────────────────────────

        [Header("Assembly")]
        [SerializeField] private AssemblyDefinition _definition;

        [Header("Session Manager (single source of truth — auto-found if null)")]
        [SerializeField] private AssemblySessionManager _sessionManager;

        [Header("Event Channels")]
        [SerializeField] private AssemblyEventRegistry _events;

        [Header("Guided Assembly")]
        [Tooltip("Delay in seconds before displaying a hint for the next available part.")]
        [SerializeField] private float _hintDelay = 10f;

        [Tooltip("When true, parts whose prerequisites are not met are visually dimmed " +
                 "and their grab is disabled.")]
        [SerializeField] private bool _gateGrabOnPrerequisites = true;

        [Header("Debug")]
        [SerializeField] private bool _logDependencyGraph = false;

        // ── Runtime state ─────────────────────────────────────────────────

        // partID → set of prerequisite partIDs not yet satisfied
        private readonly Dictionary<string, HashSet<string>> _pendingPrereqs = new();

        // partID → AssemblablePart component (cached at startup)
        private readonly Dictionary<string, AssemblablePart> _partComponents = new();

        // socketID → AssemblySocket component (cached at startup)
        private readonly Dictionary<string, AssemblySocket> _socketComponents = new();

        // Set of snapped part IDs
        private readonly HashSet<string> _snappedPartIDs = new();

        // Hint system
        private float _hintTimer;
        private string _currentHintPartID;

        // Reverse lookup built with the dependency graph: socketID → partID that
        // uses it, so the prerequisite gate callback is O(1) per socket.
        private readonly Dictionary<string, string> _socketToPartID = new();

        // ── Events ────────────────────────────────────────────────────────

        /// <summary>Raised when a part's prerequisites become satisfied and it can be grabbed.</summary>
        public event System.Action<string> OnPartUnlocked;

        /// <summary>Raised when the hint system identifies the next suggested part.</summary>
        public event System.Action<string, string> OnHintReady; // (partID, hintText)

        // ── Step-level events (consumed by AssemblyFlowVisualizer) ────────

        /// <summary>
        /// Raised when a new step begins.
        /// Parameters: (stepIndex, instruction, hint, totalSteps)
        /// </summary>
        public event System.Action<int, string, string, int> OnStepStarted;

        /// <summary>
        /// Raised when all required parts for a step have been snapped.
        /// Parameter: stepIndex (0-based).
        /// </summary>
        public event System.Action<int> OnStepCompleted;

        /// <summary>Raised when every step in the sequence is complete.</summary>
        public event System.Action OnAssemblyComplete;

        // ── Lifecycle ─────────────────────────────────────────────────────

        private void Awake()
        {
            if (_definition == null)
            {
                SDKLog.Warn("[VRAssemblySDK] SequentialAssemblyController: no AssemblyDefinition assigned.", this);
                return;
            }

            _definition.BuildLookups();
            CacheSceneComponents();
            BuildDependencyGraph();
        }

        private void Start()
        {
            // Cross-object wiring happens in Start so AssemblySessionManager.Awake
            // has already run regardless of script execution order.
            if (_sessionManager == null)
                _sessionManager = FindAnyObjectByType<AssemblySessionManager>();

            if (_sessionManager != null)
            {
                // Contribute prerequisite gating to the ONE gate writer.
                _sessionManager.AdditionalSocketGate = IsSocketAllowedByPrerequisites;
                _sessionManager.OnStepAdvanced      += HandleStepAdvanced;
                _sessionManager.OnSessionCompleted  += HandleSessionCompleted;
                _sessionManager.OnSessionReset      += HandleSessionReset;
                _sessionManager.RequestSocketGateRefresh();
            }
            else
            {
                SDKLog.Warn("[VRAssemblySDK] SequentialAssemblyController: no AssemblySessionManager " +
                            "found in scene. Snap events are raised by the session manager, so " +
                            "sequencing will be inactive without one.", this);
            }

            RefreshGrabGates();
            SubscribeToSnapEvents();
            FireInitialStep();
        }

        private void OnDestroy()
        {
            UnsubscribeFromSnapEvents();

            if (_sessionManager != null)
            {
                if (ReferenceEquals(_sessionManager.AdditionalSocketGate,
                                    (Func<string, bool>)IsSocketAllowedByPrerequisites))
                    _sessionManager.AdditionalSocketGate = null;
                _sessionManager.OnStepAdvanced     -= HandleStepAdvanced;
                _sessionManager.OnSessionCompleted -= HandleSessionCompleted;
                _sessionManager.OnSessionReset     -= HandleSessionReset;
            }
        }

        private void Update()
        {
            UpdateHintTimer();
        }

        // ── Initialisation ────────────────────────────────────────────────

        private void CacheSceneComponents()
        {
            foreach (var part in FindObjectsByType<AssemblablePart>(FindObjectsSortMode.None))
                if (!string.IsNullOrEmpty(part.PartID))
                    _partComponents[part.PartID] = part;

            foreach (var socket in FindObjectsByType<AssemblySocket>(FindObjectsSortMode.None))
                if (!string.IsNullOrEmpty(socket.SocketID))
                    _socketComponents[socket.SocketID] = socket;
        }

        private void BuildDependencyGraph()
        {
            _pendingPrereqs.Clear();
            _socketToPartID.Clear();

            foreach (var partData in _definition.parts)
            {
                if (partData == null) continue;

                var prereqs = new HashSet<string>();
                if (partData.prerequisitePartIDs != null)
                    foreach (var prereq in partData.prerequisitePartIDs)
                        prereqs.Add(prereq);

                _pendingPrereqs[partData.partID] = prereqs;

                // Reverse map: which sockets belong to this part (for O(1) gate checks)
                if (partData.validSocketIDs != null)
                    foreach (var socketID in partData.validSocketIDs)
                        _socketToPartID[socketID] = partData.partID;

                if (_logDependencyGraph)
                {
                    string prereqStr = prereqs.Count > 0 ? string.Join(", ", prereqs) : "none";
                    SDKLog.Info($"[VRAssemblySDK] Dependency: {partData.partID} requires [{prereqStr}]");
                }
            }
        }

        // ── Snap event subscription ───────────────────────────────────────

        private void SubscribeToSnapEvents()
        {
            if (_events?.onPartSnapped != null)
                _events.onPartSnapped.OnEventRaised += HandlePartSnapped;
        }

        private void UnsubscribeFromSnapEvents()
        {
            if (_events?.onPartSnapped != null)
                _events.onPartSnapped.OnEventRaised -= HandlePartSnapped;
        }

        private void HandlePartSnapped(PartSnappedPayload payload)
        {
            if (_snappedPartIDs.Contains(payload.PartID)) return;

            // Local mirror of the snapped set — DERIVED state fed by the session
            // manager's event, kept only for prerequisite resolution and hints.
            // The authoritative record lives in AssemblySessionManager.
            _snappedPartIDs.Add(payload.PartID);

            // Satisfy this part's ID in all pending prerequisite sets
            foreach (var (partID, prereqs) in _pendingPrereqs)
            {
                if (!prereqs.Contains(payload.PartID)) continue;
                prereqs.Remove(payload.PartID);

                // If all prerequisites for this part are now satisfied, unlock it
                if (prereqs.Count == 0)
                {
                    UnlockPart(partID);
                }
            }

            // Reset hint timer — player is making progress
            ResetHintTimer();

            // NOTE: step advancement removed. AssemblySessionManager owns the step
            // cursor; we re-raise its OnStepAdvanced in HandleStepAdvanced below.
        }

        // ── Session manager event consumers ───────────────────────────────

        /// <summary>
        /// Re-raises AssemblySessionManager's step advancement as this controller's
        /// presentation-level events (consumed by AssemblyFlowVisualizer, hint UI).
        /// </summary>
        private void HandleStepAdvanced(int completedStep, int nextStep, bool assemblyComplete)
        {
            OnStepCompleted?.Invoke(completedStep);

            if (!assemblyComplete && nextStep >= 0 && nextStep < _definition.steps.Count)
            {
                var step = _definition.steps[nextStep];
                OnStepStarted?.Invoke(nextStep, step.instruction, step.hint,
                                      _definition.steps.Count);
            }
        }

        /// <summary>Fires in BOTH Ordered and Free mode via the session manager.</summary>
        private void HandleSessionCompleted()
        {
            OnAssemblyComplete?.Invoke();
        }

        /// <summary>
        /// Invoked by AssemblySessionManager.ResetSession() BEFORE its BeginSession
        /// re-gates sockets — rebuild derived state here so gating sees fresh data.
        /// </summary>
        private void HandleSessionReset()
        {
            _snappedPartIDs.Clear();
            BuildDependencyGraph();
            RefreshGrabGates();
            FireInitialStep();
            ResetHintTimer();
        }

        // ── Gate management ───────────────────────────────────────────────

        private void FireInitialStep()
        {
            if (_definition.steps == null || _definition.steps.Count == 0) return;
            var step = _definition.steps[0];
            OnStepStarted?.Invoke(0, step.instruction, step.hint, _definition.steps.Count);
        }

        private void RefreshGrabGates()
        {
            // Grab gating (AssemblablePart.GrabEnabled) is THIS controller's concern;
            // socket gating belongs to AssemblySessionManager and is contributed to
            // via the AdditionalSocketGate callback — never written directly here.
            foreach (var (partID, prereqs) in _pendingPrereqs)
            {
                bool available = prereqs.Count == 0;
                SetPartGrabEnabled(partID, available || !_gateGrabOnPrerequisites);
            }
        }

        private void UnlockPart(string partID)
        {
            SetPartGrabEnabled(partID, true);

            // Prerequisite state changed → ask the single gate writer to re-gate.
            _sessionManager?.RequestSocketGateRefresh();

            OnPartUnlocked?.Invoke(partID);

            if (_logDependencyGraph)
                SDKLog.Info($"[VRAssemblySDK] Part unlocked by prerequisites: {partID}");
        }

        private void SetPartGrabEnabled(string partID, bool enabled)
        {
            if (!_partComponents.TryGetValue(partID, out var part)) return;
            if (!part.IsLocked) part.GrabEnabled = enabled;
        }

        /// <summary>
        /// Gate callback registered with AssemblySessionManager.AdditionalSocketGate.
        /// Returns false when the part that uses this socket still has unmet
        /// prerequisites (unless prerequisite gating is disabled in the Inspector).
        /// </summary>
        private bool IsSocketAllowedByPrerequisites(string socketID)
        {
            if (!_gateGrabOnPrerequisites) return true;

            // Socket not owned by any part in the definition → no opinion, allow.
            if (!_socketToPartID.TryGetValue(socketID, out var partID)) return true;

            if (!_pendingPrereqs.TryGetValue(partID, out var prereqs)) return true;
            return prereqs.Count == 0;
        }

        // ── Dynamic socket activation ─────────────────────────────────────

        /// <summary>
        /// Activate a specific socket by ID — manual override for scripted moments
        /// (e.g., revealing a hidden bolt socket after a panel is placed).
        /// NOTE: the next gate refresh (step advance, prerequisite unlock, reset)
        /// re-evaluates all sockets and may override this. For persistent gating,
        /// model it as a prerequisite instead.
        /// </summary>
        public void ActivateSocket(string socketID)
        {
            if (_socketComponents.TryGetValue(socketID, out var socket))
                socket.SetEnabled(true);
        }

        public void DeactivateSocket(string socketID)
        {
            if (_socketComponents.TryGetValue(socketID, out var socket))
                socket.SetEnabled(false);
        }

        // ── Guided assembly hints ─────────────────────────────────────────

        private void UpdateHintTimer()
        {
            if (_hintDelay <= 0f) return;

            _hintTimer += Time.deltaTime;
            if (_hintTimer < _hintDelay) return;

            _hintTimer = 0f;
            TriggerHint();
        }

        private void ResetHintTimer() => _hintTimer = 0f;

        private void TriggerHint()
        {
            // Find first available part that hasn't been snapped yet
            foreach (var partData in _definition.parts)
            {
                if (_snappedPartIDs.Contains(partData.partID)) continue;
                if (!_pendingPrereqs.TryGetValue(partData.partID, out var prereqs)) continue;
                if (prereqs.Count > 0) continue; // not yet available

                string hint = !string.IsNullOrEmpty(partData.description)
                    ? partData.description
                    : $"Try placing the {partData.displayName}.";

                OnHintReady?.Invoke(partData.partID, hint);
                _currentHintPartID = partData.partID;
                return;
            }
        }

        // ── Reset ─────────────────────────────────────────────────────────

        public void ResetSequence()
        {
            // The session manager is the single source of truth — resetting through
            // it resets BOTH systems atomically (it raises OnSessionReset, which we
            // handle in HandleSessionReset to rebuild derived state). Previously
            // this method reset only local state, silently desyncing the two.
            if (_sessionManager != null)
            {
                _sessionManager.ResetSession();
                return;
            }

            // Fallback (no session manager in scene): legacy local reset.
            HandleSessionReset();
        }

        // ── Public queries ────────────────────────────────────────────────

        public bool IsPartAvailable(string partID)
        {
            if (!_pendingPrereqs.TryGetValue(partID, out var prereqs)) return true;
            return prereqs.Count == 0;
        }

        public IReadOnlyCollection<string> GetSnappedParts() => _snappedPartIDs;
    }
}
