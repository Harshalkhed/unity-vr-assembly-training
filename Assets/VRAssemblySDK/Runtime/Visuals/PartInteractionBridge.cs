using UnityEngine;
using VRAssemblySDK.Core;
using VRAssemblySDK.StateMachine;

namespace VRAssemblySDK.Visuals
{
    /// <summary>
    /// Lightweight bridge component added alongside AssemblablePart.
    ///
    /// Exposes the currently pending (hovered) socket so that Phase 4 visual
    /// systems (GhostScoreUpdater, SnapGuideRenderer, SnapScoreHUD) can access it without
    /// coupling to AssemblySocket internals.
    ///
    /// The Phase 2 editor tool (AssemblyDefinitionBuilder) adds this automatically
    /// to every part root during setup.
    /// </summary>
    [RequireComponent(typeof(AssemblablePart))]
    public class PartInteractionBridge : MonoBehaviour
    {
        private AssemblablePart _part;

        /// <summary>
        /// The AssemblySocket the part is currently hovering; null when it is not in HoveringSocket state.
        ///
        /// Derived from the part itself (<see cref="AssemblablePart.NotifyEnterSocketRange"/> records the
        /// hovered socket before the state changes). It used to be a plain property that NOTHING set, so
        /// every consumer of it saw null and hover ghosts were never placed.
        /// </summary>
        public AssemblySocket PendingSocket
        {
            get
            {
                if (_part == null) _part = GetComponent<AssemblablePart>();
                return _part != null && _part.CurrentState == AssemblyPartState.HoveringSocket
                    ? _part.CurrentSocket as AssemblySocket
                    : null;
            }
        }
    }
}
