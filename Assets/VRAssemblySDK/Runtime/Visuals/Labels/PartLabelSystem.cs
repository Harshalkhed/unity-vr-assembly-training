using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using VRAssemblySDK.Core;
using VRAssemblySDK.Sequence;
using VRAssemblySDK.StateMachine;
using VRAssemblySDK.UI.ProcedureBoard;

namespace VRAssemblySDK.Visuals.Labels
{
    /// <summary>
    /// Floating world-space canvas labels for assemblable parts.
    ///
    /// VISUAL: a dark translucent tag (<see cref="PartLabelView"/>) — white part
    /// NAME, muted-blue part ID, status dot + text badge — floating to the
    /// viewer's RIGHT of the part, connected by a cyan leader line. The panel
    /// billboards to the camera and its scale is clamped by viewing distance.
    ///
    /// BEHAVIOUR (training flow):
    ///   • Labels appear on parts the player should pick next (current step by
    ///     default; every unsnapped part if filtering is off / Free mode).
    ///   • Grabbing the part hides its label; releasing without snapping brings
    ///     it back automatically. Snapping retires it until session reset.
    ///
    /// ARCHITECTURE:
    ///   Pure consumer of AssemblablePart.OnAnyStateChanged plus
    ///   AssemblySessionManager step events — same pattern as GhostPreviewSystem.
    ///   Rendering uses uGUI world-space Canvas + legacy Text (no TMP essentials
    ///   import required) and a LineRenderer for the leader. All labels pooled.
    ///   Status text/colour is derived from session + error events; the label
    ///   never decides completion.
    /// </summary>
    [AddComponentMenu("VR Assembly SDK/Part Label System")]
    public class PartLabelSystem : MonoBehaviour
    {
        // ── Inspector ──────────────────────────────────────────────────────

        [Header("Filtering")]
        [Tooltip("Show labels only for parts in the CURRENT step (requires an " +
                 "AssemblySessionManager). Untick to label every unsnapped part.")]
        [SerializeField] private bool _onlyCurrentStep = true;

        [Header("Content")]
        [Tooltip("Second row shows the part ID (e.g. CP-102-A).")]
        [SerializeField] private bool _showDetails = true;

        [Header("Layout (metres)")]
        [Tooltip("Panel width in metres.")]
        [SerializeField] private float _panelWidth   = 0.32f;
        [Tooltip("Horizontal gap between the part's bounds and the panel.")]
        [SerializeField] private float _sideOffset   = 0.10f;
        [Tooltip("Raise the panel above the part's centre height.")]
        [SerializeField] private float _heightOffset = 0.05f;
        [SerializeField] private float _lineWidth    = 0.0025f;

        [Header("Distance scaling")]
        [Tooltip("Viewing distance at which the label is drawn at its authored size.")]
        [SerializeField] private float _referenceDistance = 1.2f;
        [Tooltip("Scale limits so labels stay readable up close and far away.")]
        [SerializeField] private Vector2 _scaleRange = new Vector2(0.75f, 1.75f);

        [Header("Style")]
        [Tooltip("Shared board/label design tokens. Empty = built-in defaults.")]
        [SerializeField] private ProcedureBoardStyleSettings _style;
        [Tooltip("Board/label chrome text (status badges). Empty = the SDK's English default.")]
        [SerializeField] private BoardStringTable _strings;

        // ── Internal ───────────────────────────────────────────────────────

        private class LabelEntry
        {
            public AssemblablePart Part;
            public PartLabelView   View;
            public Renderer[]      Renderers;   // cached for bounds
        }

        private readonly Dictionary<string, LabelEntry> _active = new(16);
        private readonly Dictionary<string, AssemblablePart> _parts = new(16);
        private readonly Queue<LabelEntry> _pool = new(8);
        private readonly HashSet<string> _errorParts = new();   // parts flagged by an error event

        [Header("Session Manager (optional, auto-found if null)")]
        [SerializeField] private AssemblySessionManager _sessionManager;
        private AssemblyErrorHandler   _errorHandler;     // optional
        private Camera   _camera;

        // ── Lifecycle ──────────────────────────────────────────────────────

        private void Start()
        {
            if (_sessionManager == null) _sessionManager = FindAnyObjectByType<AssemblySessionManager>();
            _errorHandler   = FindAnyObjectByType<AssemblyErrorHandler>();
            if (_errorHandler != null) _errorHandler.OnErrorOccurred += HandleError;

            foreach (var part in FindObjectsByType<AssemblablePart>(FindObjectsSortMode.None))
                if (!string.IsNullOrEmpty(part.PartID))
                    _parts[part.PartID] = part;

            if (_sessionManager != null)
            {
                _sessionManager.OnStepAdvanced     += HandleStepAdvanced;
                _sessionManager.OnSessionCompleted += HandleSessionCompleted;
                _sessionManager.OnSessionReset     += HandleSessionReset;
            }

            RefreshLabels();
        }

        private void OnEnable()  => AssemblablePart.OnAnyStateChanged += HandlePartStateChanged;
        private void OnDisable() => AssemblablePart.OnAnyStateChanged -= HandlePartStateChanged;

        private void OnDestroy()
        {
            if (_errorHandler != null) _errorHandler.OnErrorOccurred -= HandleError;
            if (_sessionManager == null) return;
            _sessionManager.OnStepAdvanced     -= HandleStepAdvanced;
            _sessionManager.OnSessionCompleted -= HandleSessionCompleted;
            _sessionManager.OnSessionReset     -= HandleSessionReset;
        }

        // A placement error flags the offending part; its tag turns ERROR when it
        // reappears (rejected parts are ejected back to Idle) until the step
        // advances or the session resets.
        private void HandleError(AssemblyErrorHandler.ErrorRecord record)
        {
            if (string.IsNullOrEmpty(record.PartID)) return;
            _errorParts.Add(record.PartID);
            if (_active.TryGetValue(record.PartID, out var entry)) BindEntry(entry, entry.Part);
        }

        // ── Event handlers ─────────────────────────────────────────────────

        private void HandlePartStateChanged(
            AssemblablePart part, AssemblyPartState previous, AssemblyPartState next)
        {
            switch (next)
            {
                // Info read, hands busy, or part on its way in — label away.
                case AssemblyPartState.Grabbed:
                case AssemblyPartState.HoveringSocket:
                case AssemblyPartState.Snapping:
                case AssemblyPartState.Locked:
                case AssemblyPartState.Completed:
                    HideLabel(part.PartID);
                    break;

                // Snapped means "just installed" for an Install step (hide) but
                // "armed for extraction" for a Remove step (UnlockForRemoval
                // drops Locked -> Snapped and re-enables grab) — that's exactly
                // when the trainee needs the label. ShouldLabel already knows
                // the difference.
                case AssemblyPartState.Snapped:
                    if (ShouldLabel(part)) ShowLabel(part); else HideLabel(part.PartID);
                    break;

                // Released back into the world — label pops up again
                // (unless snapped or filtered out of the current step).
                case AssemblyPartState.Idle:
                case AssemblyPartState.Hovered:
                    if (ShouldLabel(part)) ShowLabel(part);
                    break;
            }
        }

        private void HandleStepAdvanced(int completed, int next, bool complete)
        {
            _errorParts.Clear();
            RefreshLabels();
        }
        private void HandleSessionCompleted() => HideAllLabels();
        private void HandleSessionReset()
        {
            _errorParts.Clear();
            StartCoroutine(RefreshNextFrame());
        }

        private IEnumerator RefreshNextFrame()
        {
            yield return null;   // let BeginSession reset the step cursor first
            RefreshLabels();
        }

        // ── Core ───────────────────────────────────────────────────────────

        /// <summary>Rebuilds the visible label set from current session state.</summary>
        public void RefreshLabels()
        {
            HideAllLabels();
            foreach (var part in _parts.Values)
                if (ShouldLabel(part)) ShowLabel(part);
        }

        private bool ShouldLabel(AssemblablePart part)
        {
            // A Remove step's target parts are armed via UnlockForRemoval
            // (Locked -> Snapped, grab re-enabled) — that's the "take this out"
            // moment, the mirror image of an Install step's "pick this up"
            // Idle/Hovered moment. Check that first: it has its own state rule
            // (Snapped, not Idle/Hovered) and must not fall through to the
            // install-style filtering below.
            if (TryGetCurrentStep(out var step) && step.action == StepAction.Remove)
            {
                if (step.requiredPartIDs == null || !step.requiredPartIDs.Contains(part.PartID))
                    return false;
                return part.CurrentState == AssemblyPartState.Snapped;
            }

            var state = part.CurrentState;
            if (state != AssemblyPartState.Idle && state != AssemblyPartState.Hovered)
                return false;

            if (_sessionManager != null)
            {
                if (_sessionManager.IsPartSnapped(part.PartID)) return false;

                if (_onlyCurrentStep && step != null)
                {
                    var required = step.requiredPartIDs;
                    if (required == null || !required.Contains(part.PartID)) return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Resolves the current Ordered-mode step (regardless of the
        /// _onlyCurrentStep toggle — that flag only controls the install-side
        /// filter, not remove-target detection). Returns false in Free mode,
        /// with no session, or with no steps.
        /// </summary>
        private bool TryGetCurrentStep(out AssemblyStepData step)
        {
            step = null;
            if (_sessionManager == null) return false;

            var definition = _sessionManager.Definition;
            if (definition == null || definition.mode != AssemblyMode.Ordered ||
                definition.steps == null || definition.steps.Count == 0)
                return false;

            int idx = _sessionManager.CurrentStepIndex;
            if (idx < 0 || idx >= definition.steps.Count) return false;

            step = definition.steps[idx];
            return true;
        }

        private void ShowLabel(AssemblablePart part)
        {
            if (_active.ContainsKey(part.PartID)) return;

            LabelEntry entry = _pool.Count > 0 ? _pool.Dequeue() : CreateLabel();
            entry.View.SetActive(true);
            entry.Renderers = part.GetComponentsInChildren<Renderer>(includeInactive: false);
            BindEntry(entry, part);

            _active[part.PartID] = entry;
        }

        private void BindEntry(LabelEntry entry, AssemblablePart part)
        {
            entry.Part = part;
            entry.View.Bind(BuildViewModel(part), _style, _showDetails);
        }

        /// <summary>
        /// Maps authoritative state to the label's status. Error wins; otherwise
        /// parts required by the current step are CURRENT, other labelled parts of
        /// an ordered sequence are LOCKED, and free-mode parts are AVAILABLE.
        /// Status is always emitted as text too — colour is never the only cue.
        /// </summary>
        private PartLabelViewModel BuildViewModel(AssemblablePart part)
        {
            PartLabelState state = PartLabelState.Available;

            if (_errorParts.Contains(part.PartID))
            {
                state = PartLabelState.Error;
            }
            else if (TryGetCurrentStep(out var step))
            {
                bool required = step.requiredPartIDs != null && step.requiredPartIDs.Contains(part.PartID);
                state = required ? PartLabelState.Current : PartLabelState.Blocked;
            }

            return PartLabelViewModel.Create(part.PartID, part.PartName, state, _strings);
        }

        private void HideLabel(string partID)
        {
            if (!_active.TryGetValue(partID, out var entry)) return;
            _active.Remove(partID);
            entry.Part = null;
            entry.View.SetActive(false);
            _pool.Enqueue(entry);
        }

        private void HideAllLabels()
        {
            foreach (var kv in _active)
            {
                kv.Value.Part = null;
                kv.Value.View.SetActive(false);
                _pool.Enqueue(kv.Value);
            }
            _active.Clear();
        }

        // ── Label construction ─────────────────────────────────────────────

        private LabelEntry CreateLabel() =>
            new LabelEntry { View = PartLabelView.Create(transform, _panelWidth, _lineWidth) };

        // ── Per-frame placement ────────────────────────────────────────────
        // Panel floats to the CAMERA-RIGHT of the part (always beside it from
        // the viewer's perspective); leader line runs from the part's bounds to
        // the panel's left edge.
        //
        // BILLBOARD METHOD: the canvas is aligned with the CAMERA'S OWN
        // orientation (forward = camera forward), the standard XR HUD idiom.
        // Unlike LookRotation(panel − camera), this keeps the canvas's local +X
        // matching the viewer's right at every approach angle — the panel can
        // NEVER appear mirrored/inverted, including when walking in from behind
        // the part.
        private void LateUpdate()
        {
            if (_active.Count == 0) return;

            AcquireCamera();
            if (_camera == null) return;

            // Camera axes, flattened to horizontal so panels stay upright.
            Vector3 camFwd = _camera.transform.forward;
            camFwd.y = 0f;
            camFwd = camFwd.sqrMagnitude > 0.001f ? camFwd.normalized : Vector3.forward;

            Vector3 camRight = _camera.transform.right;
            camRight.y = 0f;
            camRight = camRight.sqrMagnitude > 0.001f ? camRight.normalized : Vector3.right;

            // One rotation shared by every panel this frame: canvas forward ==
            // view forward ⇒ front face toward the viewer, +X == viewer right.
            Quaternion panelRot = Quaternion.LookRotation(camFwd, Vector3.up);

            foreach (var kv in _active)
            {
                var entry = kv.Value;
                if (entry.Part == null || entry.Renderers == null) continue;

                // World AABB of the part's visible meshes.
                bool hasBounds = false;
                Bounds b = default;
                foreach (var r in entry.Renderers)
                {
                    if (r == null || !r.enabled) continue;
                    if (!hasBounds) { b = r.bounds; hasBounds = true; }
                    else            { b.Encapsulate(r.bounds); }
                }
                if (!hasBounds) continue;

                // Horizontal reach of the part along the camera-right axis.
                float reach = Mathf.Abs(b.extents.x * camRight.x)
                            + Mathf.Abs(b.extents.z * camRight.z);

                // Panel LEFT edge (pivot) sits at side offset from the bounds;
                // with +X == viewer right, the body extends AWAY from the part.
                Vector3 anchor = b.center + camRight * (reach + _sideOffset);
                anchor.y = b.center.y + _heightOffset;

                // Distance-clamped scale keeps the tag readable up close and far away.
                float dist  = Vector3.Distance(_camera.transform.position, anchor);
                float scale = Mathf.Clamp(dist / Mathf.Max(0.1f, _referenceDistance),
                                          _scaleRange.x, _scaleRange.y);

                // Leader line: from the nearest point on the part's bounds to
                // the panel's left edge (the tag grows away from the line, so it
                // never crosses the part name).
                entry.View.Place(anchor, panelRot, b.ClosestPoint(anchor), scale, _lineWidth);
            }
        }

        /// <summary>
        /// XR-robust camera lookup: Camera.main covers the standard XR Origin
        /// (its camera ships tagged MainCamera); fall back to any enabled camera
        /// for rigs with custom tags.
        /// </summary>
        private void AcquireCamera()
        {
            if (_camera != null && _camera.isActiveAndEnabled) return;

            _camera = Camera.main;
            if (_camera != null) return;

            var all = Camera.allCameras;
            if (all.Length > 0) _camera = all[0];
        }
    }
}
