using System;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Filtering;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace VRAssemblySDK.Interaction.Backend
{
    /// <summary>
    /// XRI implementation of <see cref="ISocketBackend"/>: wraps the socket's XRSocketInteractor and republishes
    /// its select/hover events as backend events. Behaviour is identical to the direct XRI wiring AssemblySocket
    /// used before the backend seam existed (STEP_MODEL_GENERALIZATION_PLAN.md's sibling item, the socket side of
    /// UNIVERSALITY_EVALUATION.md #5).
    ///
    /// Added automatically by AssemblySocket when it finds an XRSocketInteractor and no other ISocketBackend is
    /// present — same convention as <see cref="XRIPartBackend"/> — so existing scenes need no changes.
    /// </summary>
    [DisallowMultipleComponent]
    public class XRISocketBackend : MonoBehaviour, ISocketBackend
    {
        public event Action<Component> PartEntered;
        public event Action<Component> PartExited;
        public event Action<Component> PartHoverEntered;
        public event Action<Component> PartHoverExited;

        private XRSocketInteractor _socket;
        private Func<Component, bool> _canAccept;

        public Transform AttachTransform
        {
            get => _socket != null ? _socket.attachTransform : null;
            set { if (_socket != null) _socket.attachTransform = value; }
        }

        public bool SocketEnabled
        {
            get => _socket != null && _socket.socketActive;
            set { if (_socket != null) _socket.socketActive = value; }
        }

        public Component AsComponent => this;

        public void SetAcceptancePredicate(Func<Component, bool> canAccept) => _canAccept = canAccept;

        /// <summary>Cancels whatever currently selects the socket (its occupant), synchronously.</summary>
        public void ForceRelease()
        {
            if (_socket == null || !_socket.hasSelection) return;
            _socket.interactionManager?.CancelInteractorSelection((IXRSelectInteractor)_socket);
        }

        private void Awake()
        {
            _socket = GetComponent<XRSocketInteractor>();
            if (_socket == null)
            {
                SDKLog.Warn("[VRAssemblySDK] XRISocketBackend requires an XRSocketInteractor.", this);
                return;
            }

            // XRI 2.x composition point: CanSelect() runs every registered filter, for every snap path
            // (hover-auto-select, ForceSelect, programmatic) — no subclassing required.
            _socket.selectFilters.Add(new AcceptanceFilter(this));

            _socket.selectEntered.AddListener(OnSelectEntered);
            _socket.selectExited.AddListener(OnSelectExited);
            _socket.hoverEntered.AddListener(OnHoverEntered);
            _socket.hoverExited.AddListener(OnHoverExited);
        }

        private void OnDestroy()
        {
            if (_socket == null) return;
            _socket.selectEntered.RemoveListener(OnSelectEntered);
            _socket.selectExited.RemoveListener(OnSelectExited);
            _socket.hoverEntered.RemoveListener(OnHoverEntered);
            _socket.hoverExited.RemoveListener(OnHoverExited);
        }

        private void OnSelectEntered(SelectEnterEventArgs args) => PartEntered?.Invoke(args.interactableObject?.transform);
        private void OnSelectExited(SelectExitEventArgs args)   => PartExited?.Invoke(args.interactableObject?.transform);
        private void OnHoverEntered(HoverEnterEventArgs args)   => PartHoverEntered?.Invoke(args.interactableObject?.transform);
        private void OnHoverExited(HoverExitEventArgs args)     => PartHoverExited?.Invoke(args.interactableObject?.transform);

        /// <summary>IXRSelectFilter that defers entirely to whatever predicate AssemblySocket installed — this
        /// class carries no SDK-level acceptance logic of its own, only the XRI composition plumbing.</summary>
        private sealed class AcceptanceFilter : IXRSelectFilter
        {
            private readonly XRISocketBackend _backend;
            public bool canProcess => true;
            public AcceptanceFilter(XRISocketBackend backend) => _backend = backend;

            // Fail CLOSED with no predicate installed yet — an open socket that accepts anything is a worse
            // failure mode than a closed one that accepts nothing (AssemblySocket always installs one in its
            // own Awake, immediately after adding this backend; nothing can select through XRI before then).
            public bool Process(IXRSelectInteractor interactor, IXRSelectInteractable interactable) =>
                _backend._canAccept != null && _backend._canAccept(interactable.transform);
        }
    }
}
