using System;
using System.Collections.Generic;
using Oculus.Interaction;
using UnityEngine;

namespace VRAssemblySDK.Interaction.Backend.MetaISDK
{
    /// <summary>
    /// Meta Interaction SDK implementation of <see cref="IPartInteractor"/> — the hands-first counterpart of
    /// <see cref="XRIPartBackend"/>. Observes the part's <see cref="Grabbable"/>, which every ISDK interaction that
    /// moves the part reports to (hand grab, distance grab, and the part's own <see cref="SnapInteractor"/> when a
    /// socket takes it), and republishes those pointer events as backend events.
    ///
    /// Semantics match the XRI backend on purpose, so <c>AssemblablePart</c>'s state machine needs no changes: a
    /// socket snapping the part counts as "grabbed" exactly like XRI's socket select does, and
    /// <see cref="GrabEnabled"/> = false cancels a grab in progress just like disabling an XRGrabInteractable.
    ///
    /// Not auto-added: Core cannot reference Meta types without making Meta a hard dependency of the SDK (desktop
    /// and WebXR builds have no Meta SDK). Add it explicitly; the required <see cref="Grabbable"/> comes with it.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Grabbable))]
    public class ISDKPartBackend : MonoBehaviour, IPartInteractor
    {
        public event Action Grabbed;
        public event Action Released;
        public event Action HoverEntered;
        public event Action HoverExited;

        private Grabbable _grabbable;
        private readonly PointerCountTracker _tracker = new();
        private readonly List<MonoBehaviour> _grabInteractables = new();
        private readonly List<SnapInteractor> _snapInteractors = new();
        private bool _resolved;
        private bool _grabEnabled = true;

        public bool IsGrabbed => _tracker.IsSelected;

        public bool GrabEnabled
        {
            get => _grabEnabled;
            set
            {
                _grabEnabled = value;
                if (_resolved) ApplyGrabEnabled();   // before Start: applied once the interactables are known
            }
        }

        public Component AsComponent => this;

        private void Awake()
        {
            _grabbable = GetComponent<Grabbable>();
            _grabbable.WhenPointerEventRaised += OnPointerEvent;
            _tracker.HoverEntered += RaiseHoverEntered;
            _tracker.HoverExited  += RaiseHoverExited;
            _tracker.Selected     += RaiseGrabbed;
            _tracker.Unselected   += RaiseReleased;
        }

        // Start, not Awake: every interactable/interactor under the part exists and has run Awake by now.
        private void Start()
        {
            Resolve();
            if (!_grabEnabled) ApplyGrabEnabled();   // leave author-disabled interactables alone otherwise
        }

        private void OnDestroy()
        {
            if (_grabbable != null) _grabbable.WhenPointerEventRaised -= OnPointerEvent;
        }

        /// <summary>Cancels every hand/distance grab of this part and any socket snap still holding it.</summary>
        public void ForceRelease()
        {
            if (!_resolved) Resolve();

            foreach (var mb in _grabInteractables)
                if (mb != null && mb.enabled && ((IInteractableView)mb).State == InteractableState.Select)
                    Cycle(mb);

            foreach (var snap in _snapInteractors)
                if (snap != null && snap.enabled && snap.State == InteractorState.Select)
                    Cycle(snap);
        }

        // Disable() is ISDK's own symmetric teardown (both sides of the relationship are told), unlike poking the
        // interactable's internal selecting list, which ISDK documents as unsafe outside the interactor flow.
        private static void Cycle(MonoBehaviour mb)
        {
            mb.enabled = false;
            mb.enabled = true;
        }

        private void OnPointerEvent(PointerEvent _) =>
            _tracker.Update(_grabbable.PointsCount, _grabbable.SelectingPointsCount);

        private void ApplyGrabEnabled()
        {
            foreach (var mb in _grabInteractables)
                if (mb != null) mb.enabled = _grabEnabled;
        }

        // ponytail: every non-snap interactable under the part counts as a grab handle. Add an explicit list if a
        // part ever carries a poke button that must stay live while sequencing has the part's grab gated off.
        private void Resolve()
        {
            _grabInteractables.Clear();
            _snapInteractors.Clear();

            foreach (var mb in GetComponentsInChildren<MonoBehaviour>(includeInactive: true))
            {
                if (mb == null || !Owns(mb)) continue;

                // A SnapInteractable under a part is a socket for OTHER parts (sub-assembly); gating this part's
                // grab must never close it.
                if (mb is IInteractable && !(mb is SnapInteractable)) _grabInteractables.Add(mb);
                else if (mb is SnapInteractor snap) _snapInteractors.Add(snap);
            }
            _resolved = true;
        }

        // Parts nest (a snapped part is parented under a socket on another part): only components whose nearest
        // part backend is this one belong to this part.
        private bool Owns(Component c) => c.GetComponentInParent<ISDKPartBackend>(includeInactive: true) == this;

        private void RaiseHoverEntered() => HoverEntered?.Invoke();
        private void RaiseHoverExited()  => HoverExited?.Invoke();
        private void RaiseGrabbed()      => Grabbed?.Invoke();
        private void RaiseReleased()     => Released?.Invoke();
    }
}
