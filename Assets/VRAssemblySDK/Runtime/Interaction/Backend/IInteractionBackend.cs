using System;
using UnityEngine;

namespace VRAssemblySDK.Interaction.Backend
{
    /// <summary>
    /// Abstraction over the per-PART interaction driver (XRI XRGrabInteractable,
    /// Meta Interaction SDK Grabbable, desktop mouse, …).
    ///
    /// AssemblablePart talks ONLY to this interface — never to a concrete
    /// interaction toolkit. A backend translates its toolkit's grab/hover
    /// signals into these events and exposes a single "can this be grabbed"
    /// gate (used by sequencing to lock/unlock parts).
    ///
    /// This is Phase 1 of the multi-backend refactor: the XRI implementation
    /// (XRIPartBackend) preserves today's behaviour exactly; a Meta backend
    /// (distance grab, snap zones) plugs in later with no core changes.
    /// </summary>
    public interface IPartInteractor
    {
        /// <summary>Raised when the part is grabbed by any interactor.</summary>
        event Action Grabbed;

        /// <summary>Raised when the part is released.</summary>
        event Action Released;

        /// <summary>Raised when an interactor begins hovering the part.</summary>
        event Action HoverEntered;

        /// <summary>Raised when the last interactor stops hovering the part.</summary>
        event Action HoverExited;

        /// <summary>True while at least one interactor is selecting (holding) the part.</summary>
        bool IsGrabbed { get; }

        /// <summary>
        /// Enable/disable grabbing. Sequencing toggles this to gate which parts
        /// the trainee can pick up in the current step.
        /// </summary>
        bool GrabEnabled { get; set; }

        /// <summary>
        /// Drops the part from whatever is holding it (hand or socket) without
        /// waiting for the user. Used by session reset so nothing is still being
        /// carried or held while parts are returned to their starting poses.
        /// </summary>
        void ForceRelease() { }

        /// <summary>The backing MonoBehaviour (for GetComponent / transform access).</summary>
        Component AsComponent { get; }
    }

    /// <summary>
    /// Abstraction over the per-SOCKET interaction driver.
    ///
    /// AssemblySocket talks ONLY to this interface. A backend wires its toolkit's
    /// socket/snap-zone events into these callbacks and exposes the attach
    /// transform + enable flag. The validate hook lets the SDK's SnapValidator
    /// pipeline veto a snap regardless of backend.
    /// </summary>
    public interface ISocketBackend
    {
        /// <summary>Raised when a part is selected/snapped INTO the socket. Arg: the part's root Component.</summary>
        event Action<Component> PartEntered;

        /// <summary>Raised when a part leaves the socket. Arg: the part's root Component.</summary>
        event Action<Component> PartExited;

        /// <summary>Raised when a part begins hovering the socket. Arg: the part's root Component.</summary>
        event Action<Component> PartHoverEntered;

        /// <summary>Raised when a part stops hovering the socket. Arg: the part's root Component.</summary>
        event Action<Component> PartHoverExited;

        /// <summary>Where snapped parts align (position + rotation).</summary>
        Transform AttachTransform { get; set; }

        /// <summary>Whether the socket currently accepts parts.</summary>
        bool SocketEnabled { get; set; }

        /// <summary>
        /// Installs the SDK's snap-acceptance test into the backend so EVERY
        /// snap path (auto, force, programmatic) runs it. Returns true to allow.
        /// </summary>
        void SetAcceptancePredicate(Func<Component, bool> canAccept);

        /// <summary>
        /// Forces whatever currently occupies this socket to be released immediately (used by session reset:
        /// clearing the socket's own bookkeeping is not enough if the backend's interactor would keep holding
        /// or pulling the part toward its attach point).
        /// </summary>
        void ForceRelease() { }

        /// <summary>The backing MonoBehaviour (for GetComponent / transform access).</summary>
        Component AsComponent { get; }
    }
}
