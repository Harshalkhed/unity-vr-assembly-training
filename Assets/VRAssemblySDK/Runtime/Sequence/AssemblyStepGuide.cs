using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using VRAssemblySDK.Core;
using VRAssemblySDK.Visuals.Ghost;

namespace VRAssemblySDK.Sequence
{
    /// <summary>
    /// Step-by-step visual guidance: shows a persistent semi-transparent ghost of
    /// each CURRENT-step part at its target socket, so the player always sees
    /// what to grab next and where it goes. When the real part snaps in, its
    /// ghost disappears and the next step's ghosts appear.
    ///
    /// This replaces the manual "VRStepManager + hand-placed ghost meshes"
    /// workflow: sockets, target poses and step membership all come from the
    /// wizard-generated AssemblyDefinition — nothing to wire by hand.
    ///
    /// ARCHITECTURE:
    ///   Pure consumer. AssemblySessionManager owns step state and raises
    ///   OnStepAdvanced / OnSessionReset / OnSessionCompleted; ghosts are built
    ///   and pooled by GhostPreviewSystem (single ghost implementation in the
    ///   SDK). This component only decides WHICH guide ghosts should exist.
    /// </summary>
    [AddComponentMenu("VR Assembly SDK/Assembly Step Guide")]
    public class AssemblyStepGuide : MonoBehaviour
    {
        [Header("References (auto-found if null)")]
        [SerializeField] private AssemblySessionManager _sessionManager;
        [SerializeField] private GhostPreviewSystem     _ghostSystem;

        [Header("Behaviour")]
        [Tooltip("Free mode has no steps — when ticked, show guide ghosts for ALL " +
                 "unsnapped parts at once instead.")]
        [SerializeField] private bool _showAllInFreeMode = true;

        // PartID → scene component, cached once.
        private readonly Dictionary<string, AssemblablePart> _parts = new();

        private void Start()
        {
            if (_sessionManager == null)
                _sessionManager = FindAnyObjectByType<AssemblySessionManager>();
            if (_ghostSystem == null)
                _ghostSystem = FindAnyObjectByType<GhostPreviewSystem>();

            if (_sessionManager == null || _ghostSystem == null)
            {
                SDKLog.Warn("[VRAssemblySDK] AssemblyStepGuide: needs an AssemblySessionManager " +
                            "and a GhostPreviewSystem in the scene. Guidance disabled.", this);
                enabled = false;
                return;
            }

            foreach (var part in FindObjectsByType<AssemblablePart>(FindObjectsSortMode.None))
                if (!string.IsNullOrEmpty(part.PartID))
                    _parts[part.PartID] = part;

            _sessionManager.OnStepAdvanced     += HandleStepAdvanced;
            _sessionManager.OnSessionCompleted += HandleSessionCompleted;
            _sessionManager.OnSessionReset     += HandleSessionReset;
            _sessionManager.OnSessionBegan     += RefreshGuides;
            _sessionManager.OnPartUnstaged     += HandlePartUnstaged;

            RefreshGuides();
        }

        private void OnDestroy()
        {
            if (_sessionManager == null) return;
            _sessionManager.OnStepAdvanced     -= HandleStepAdvanced;
            _sessionManager.OnSessionCompleted -= HandleSessionCompleted;
            _sessionManager.OnSessionReset     -= HandleSessionReset;
            _sessionManager.OnSessionBegan     -= RefreshGuides;
            _sessionManager.OnPartUnstaged     -= HandlePartUnstaged;
        }

        // ── Event handlers ─────────────────────────────────────────────────

        private void HandleStepAdvanced(int completedStep, int nextStep, bool complete)
        {
            if (!complete) RefreshGuides();
        }

        // A parked part was picked back up: its tray ghost (hidden when it snapped into the slot) returns.
        private void HandlePartUnstaged(string partID) => RefreshGuides();

        private void HandleSessionCompleted() => _ghostSystem.HideAllGuideGhosts();

        private void HandleSessionReset()
        {
            // OnSessionReset fires BEFORE BeginSession resets the step cursor —
            // rebuild one frame later so we read the fresh cursor.
            StartCoroutine(RefreshNextFrame());
        }

        private IEnumerator RefreshNextFrame()
        {
            yield return null;
            RefreshGuides();
        }

        // ── Core ───────────────────────────────────────────────────────────

        /// <summary>
        /// Clears all guide ghosts and shows fresh ones for every not-yet-snapped
        /// part of the current step (or all parts in Free mode).
        /// </summary>
        public void RefreshGuides()
        {
            _ghostSystem.HideAllGuideGhosts();

            var definition = _sessionManager.Definition;
            if (definition == null || _sessionManager.IsComplete) return;

            if (definition.mode == AssemblyMode.Free)
            {
                if (!_showAllInFreeMode) return;
                foreach (var partData in definition.parts)
                    if (partData != null) ShowGuideFor(partData.partID);
                return;
            }

            int stepIndex = _sessionManager.CurrentStepIndex;
            if (definition.steps == null ||
                stepIndex < 0 || stepIndex >= definition.steps.Count) return;

            var step = definition.steps[stepIndex];
            if (step.requiredPartIDs == null) return;

            // Remove steps: the parts are IN their sockets, so there is nothing to
            // place THERE. When the step also requires parking the part on the
            // tray/table, the goal is the tray slot — show the ghost of the part
            // resting where it should be put down.
            if (step.action == StepAction.Remove)
            {
                // Whenever the part has a tray slot (ShowStagingGuideFor skips parts without one).
                foreach (var partID in step.requiredPartIDs)
                    ShowStagingGuideFor(partID);
                return;
            }

            foreach (var partID in step.requiredPartIDs)
                ShowGuideFor(partID);
        }

        private void ShowStagingGuideFor(string partID)
        {
            if (_sessionManager.IsPartStaged(partID)) return;
            if (!_parts.TryGetValue(partID, out var part)) return;
            if (!_sessionManager.TryGetStagingSocketForPart(partID, out var slot)) return;
            if (slot.SnapTransform == null) return;

            _ghostSystem.ShowGuideGhost(part, slot.SnapTransform.position,
                                        slot.SnapTransform.rotation, slot.transform, stagingTarget: true);
        }

        private void ShowGuideFor(string partID)
        {
            if (_sessionManager.IsPartSnapped(partID)) return;
            if (!_parts.TryGetValue(partID, out var part)) return;
            if (!_sessionManager.TryGetSocketForPart(partID, out var socket)) return;
            if (socket.SnapTransform == null) return;

            // Parent under the socket so the guide follows if the assembly
            // station is repositioned at runtime (socket world scale is
            // self-normalised to 1, so parenting is scale-safe).
            _ghostSystem.ShowGuideGhost(
                part,
                socket.SnapTransform.position,
                socket.SnapTransform.rotation,
                socket.transform);
        }
    }
}
