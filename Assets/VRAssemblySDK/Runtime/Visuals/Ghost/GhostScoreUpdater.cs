using UnityEngine;
using VRAssemblySDK.Core;
using VRAssemblySDK.Interaction.Alignment;
using VRAssemblySDK.StateMachine;

namespace VRAssemblySDK.Visuals.Ghost
{
    /// <summary>
    /// Per-frame bridge that reads RuntimeAlignmentSolver snap scores and
    /// pushes them to GhostPreviewSystem.
    ///
    /// This MonoBehaviour runs a lightweight Update() only while at least one
    /// part is in HoveringSocket state. It tracks the active hovered part and
    /// its pending socket, samples the alignment score, and forwards both
    /// the score and the socket snap transform to the ghost system.
    ///
    /// DESIGN: Keeps GhostPreviewSystem free of per-frame Update overhead
    /// (it only responds to state-change events). The score updater is the sole
    /// per-frame component in the ghost pipeline.
    /// </summary>
    [RequireComponent(typeof(GhostPreviewSystem))]
    public class GhostScoreUpdater : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private RuntimeAlignmentSolver _alignmentSolver;

        // ── Internal ───────────────────────────────────────────────────────

        private GhostPreviewSystem _ghostSystem;

        private AssemblablePart _trackedPart;
        private AssemblySocket  _trackedSocket;

        // ── Lifecycle ──────────────────────────────────────────────────────

        private void Awake()
        {
            _ghostSystem = GetComponent<GhostPreviewSystem>();
        }

        private void OnEnable()
        {
            AssemblablePart.OnAnyStateChanged += HandleStateChanged;
        }

        private void OnDisable()
        {
            AssemblablePart.OnAnyStateChanged -= HandleStateChanged;
            _trackedPart   = null;
            _trackedSocket = null;
        }

        private void Update()
        {
            if (_trackedPart == null || _trackedSocket == null) return;

            // Keep ghost anchored to socket snap position every frame
            var snapT = _trackedSocket.SnapTransform;
            _ghostSystem.UpdateGhostTransform(
                _trackedPart.PartID,
                snapT.position,
                snapT.rotation);

            // ScoreAlignment(AssemblablePart, AssemblySocket) — correct overload
            if (_alignmentSolver != null)
            {
                var scoreResult = _alignmentSolver.ScoreAlignment(_trackedPart, _trackedSocket);
                _ghostSystem.UpdateGhostScore(_trackedPart.PartID, scoreResult.Combined);
            }
            else
            {
                // No solver: fall back to binary CanAccept result
                bool canAccept = _trackedSocket.CanAccept(
                    _trackedPart.GetComponent<Interfaces.IAssemblable>());
                _ghostSystem.UpdateGhostScore(_trackedPart.PartID, canAccept ? 1f : 0f);
            }
        }

        // ── Internal helpers ───────────────────────────────────────────────

        private void HandleStateChanged(
            AssemblablePart part,
            AssemblyPartState previous,
            AssemblyPartState next)
        {
            if (next == AssemblyPartState.HoveringSocket)
            {
                _trackedPart   = part;
                // PartInteractionBridge.PendingSocket is set by AssemblySocket
                // during OnTriggerEnter — type is AssemblySocket, not Transform
                _trackedSocket = part.GetComponent<PartInteractionBridge>()?.PendingSocket;
            }
            else if (part == _trackedPart)
            {
                _trackedPart   = null;
                _trackedSocket = null;
            }
        }
    }
}
