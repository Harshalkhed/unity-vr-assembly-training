using System;
using System.Collections.Generic;
using Oculus.Interaction;
using UnityEngine;
using VRAssemblySDK.Core;

namespace VRAssemblySDK.Interaction.Backend.MetaISDK
{
    /// <summary>
    /// Meta Interaction SDK implementation of <see cref="ISocketBackend"/> — the hands-first counterpart of
    /// <see cref="XRISocketBackend"/>. ISDK models snapping the other way round from XRI: the PART carries the
    /// <see cref="SnapInteractor"/> and the SOCKET carries the <see cref="SnapInteractable"/>. This backend sits on
    /// the socket and observes its SnapInteractable, so <c>AssemblySocket</c> still sees one socket-side event stream.
    ///
    /// Wiring into ISDK:
    /// - Acceptance: installed as the SnapInteractable's interactor filter, so ISDK never even offers a socket that
    ///   AssemblySocket's rules or SnapValidators reject. This REPLACES any interactor filters authored on that
    ///   SnapInteractable (ISDK exposes no way to append) — gate SDK sockets with SnapValidator components instead.
    /// - Attach point: installed as the SnapInteractable's snap-pose delegate, so the ISDK ease-in moves the part
    ///   toward <see cref="AttachTransform"/>. AssemblySocket.FinalizeSnap then sets the exact pose regardless.
    ///
    /// Not auto-added (same reason as <see cref="ISDKPartBackend"/>); the required SnapInteractable comes with it.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(SnapInteractable))]
    public class ISDKSocketBackend : MonoBehaviour, ISocketBackend, IGameObjectFilter, ISnapPoseDelegate
    {
        public event Action<Component> PartEntered;
        public event Action<Component> PartExited;
        public event Action<Component> PartHoverEntered;
        public event Action<Component> PartHoverExited;

        private SnapInteractable _snap;
        private Func<Component, bool> _canAccept;

        public Transform AttachTransform { get; set; }

        public bool SocketEnabled
        {
            get => _snap != null && _snap.enabled;
            set { if (_snap != null) _snap.enabled = value; }
        }

        public Component AsComponent => this;

        public void SetAcceptancePredicate(Func<Component, bool> canAccept) => _canAccept = canAccept;

        private void Awake()
        {
            _snap = GetComponent<SnapInteractable>();

            // Both injections also write the SnapInteractable's serialized fields, so they hold whichever of the
            // two components' Awake runs first.
            _snap.InjectOptionalInteractorFilters(new List<IGameObjectFilter> { this });
            _snap.InjectOptionalSnapPoseDelegate(this);

            _snap.WhenInteractorAdded.Action          += OnHoverAdded;
            _snap.WhenInteractorRemoved.Action        += OnHoverRemoved;
            _snap.WhenSelectingInteractorAdded.Action += OnSelectAdded;
            _snap.WhenSelectingInteractorRemoved.Action += OnSelectRemoved;
        }

        private void OnDestroy()
        {
            if (_snap == null) return;
            _snap.WhenInteractorAdded.Action          -= OnHoverAdded;
            _snap.WhenInteractorRemoved.Action        -= OnHoverRemoved;
            _snap.WhenSelectingInteractorAdded.Action -= OnSelectAdded;
            _snap.WhenSelectingInteractorRemoved.Action -= OnSelectRemoved;
        }

        /// <summary>Drops whatever part's SnapInteractor currently holds this socket, synchronously.</summary>
        public void ForceRelease()
        {
            if (_snap == null || !_snap.enabled || _snap.State != InteractableState.Select) return;
            _snap.enabled = false;   // ISDK's Disable() unselects every selecting interactor, both sides told
            _snap.enabled = true;
        }

        private void OnHoverAdded(SnapInteractor i)    => Raise(PartHoverEntered, i);
        private void OnHoverRemoved(SnapInteractor i)  => Raise(PartHoverExited, i);
        private void OnSelectAdded(SnapInteractor i)   => Raise(PartEntered, i);
        private void OnSelectRemoved(SnapInteractor i) => Raise(PartExited, i);

        private static void Raise(Action<Component> evt, SnapInteractor interactor)
        {
            var part = ResolvePart(interactor != null ? interactor.gameObject : null);
            if (part != null) evt?.Invoke(part);
        }

        /// <summary>The part an interactor belongs to. The SnapInteractor usually sits on a child of the part, and a
        /// snapped part is itself nested under another part's socket — the NEAREST part ancestor is the owner.</summary>
        public static Component ResolvePart(GameObject interactorObject) =>
            interactorObject != null ? interactorObject.GetComponentInParent<AssemblablePart>(includeInactive: true) : null;

        // ── IGameObjectFilter ──────────────────────────────────────────────────

        // Fail CLOSED with no predicate yet, same as XRISocketBackend: a socket that accepts anything is a worse
        // failure than one that briefly accepts nothing (AssemblySocket installs the predicate in its own Awake).
        public bool Filter(GameObject interactorObject)
        {
            if (_canAccept == null) return false;
            var part = ResolvePart(interactorObject);
            return part != null && _canAccept(part);
        }

        // ── ISnapPoseDelegate ──────────────────────────────────────────────────
        // Single-occupant socket: no per-element layout to track, every element snaps to the attach point.

        public void TrackElement(int id, Pose p) { }
        public void UntrackElement(int id) { }
        public void SnapElement(int id, Pose pose) { }
        public void UnsnapElement(int id) { }
        public void MoveTrackedElement(int id, Pose p) { }

        public bool SnapPoseForElement(int id, Pose pose, out Pose result)
        {
            var t = AttachTransform != null ? AttachTransform : transform;
            result = new Pose(t.position, t.rotation);
            return true;
        }
    }
}
