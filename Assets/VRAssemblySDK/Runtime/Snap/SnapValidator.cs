using UnityEngine;

namespace VRAssemblySDK.Snap
{
    /// <summary>
    /// Base class for component-based snap validators (ported from VRBuilder's Validator pattern).
    ///
    /// Add one or more SnapValidator subclasses alongside AssemblySocket to restrict
    /// which parts may snap. All active validators must pass for a snap to be accepted.
    ///
    /// Built-in validators:
    ///   - PartIDValidator     — accepts specific part IDs (replaces acceptsPartID string)
    ///   - PartTagValidator    — accepts parts with a specific Unity tag
    ///   - AssemblyStepValidator — accepts parts at or after a given assembly step index
    ///
    /// Custom validators: subclass SnapValidator and override Validate().
    /// </summary>
    public abstract class SnapValidator : MonoBehaviour
    {
        /// <summary>
        /// Returns true when the given GameObject is allowed to snap into this socket.
        /// Called by AssemblySocket.CanAccept() before any snap is committed.
        /// </summary>
        public abstract bool Validate(GameObject candidatePart);

        // OnEnable/OnDisable must be present so Unity shows the enabled checkbox
        // in the Inspector, allowing validators to be toggled at runtime.
        protected virtual void OnEnable()  { }
        protected virtual void OnDisable() { }
    }
}
