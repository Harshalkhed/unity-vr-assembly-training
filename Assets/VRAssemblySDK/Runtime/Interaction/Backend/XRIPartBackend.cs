using System;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace VRAssemblySDK.Interaction.Backend
{
    /// <summary>
    /// XRI implementation of <see cref="IPartInteractor"/>: wraps the part's
    /// XRGrabInteractable and republishes its select/hover events as backend
    /// events. Behaviour is identical to the direct XRI wiring AssemblablePart
    /// used before the backend seam existed.
    ///
    /// Added automatically by AssemblablePart when it finds an XRGrabInteractable
    /// and no other IPartInteractor is present, so existing scenes need no
    /// changes. A Meta backend component, if present, is used instead.
    /// </summary>
    [DisallowMultipleComponent]
    public class XRIPartBackend : MonoBehaviour, IPartInteractor
    {
        public event Action Grabbed;
        public event Action Released;
        public event Action HoverEntered;
        public event Action HoverExited;

        private XRGrabInteractable _grab;

        public bool IsGrabbed => _grab != null && _grab.isSelected;

        public bool GrabEnabled
        {
            get => _grab != null && _grab.enabled;
            set { if (_grab != null) _grab.enabled = value; }
        }

        public Component AsComponent => this;

        /// <summary>Cancels any hand/socket selection of this part immediately.</summary>
        public void ForceRelease()
        {
            if (_grab == null || !_grab.isSelected) return;
            var manager = _grab.interactionManager;
            if (manager != null) manager.CancelInteractableSelection((UnityEngine.XR.Interaction.Toolkit.Interactables.IXRSelectInteractable)_grab);
        }

        private void Awake()
        {
            _grab = GetComponent<XRGrabInteractable>();
            if (_grab == null)
            {
               Console.WriteLine("[VRAssemblySDK] XRIPartBackend requires an XRGrabInteractable.", this);
                return;
            }

            _grab.selectEntered.AddListener(OnSelectEntered);
            _grab.selectExited.AddListener(OnSelectExited);
            _grab.hoverEntered.AddListener(OnHoverEntered);
            _grab.hoverExited.AddListener(OnHoverExited);
        }

        private void OnDestroy()
        {
            if (_grab == null) return;
            _grab.selectEntered.RemoveListener(OnSelectEntered);
            _grab.selectExited.RemoveListener(OnSelectExited);
            _grab.hoverEntered.RemoveListener(OnHoverEntered);
            _grab.hoverExited.RemoveListener(OnHoverExited);
        }

        private void OnSelectEntered(SelectEnterEventArgs _) => Grabbed?.Invoke();
        private void OnSelectExited(SelectExitEventArgs _)   => Released?.Invoke();
        private void OnHoverEntered(HoverEnterEventArgs _)   => HoverEntered?.Invoke();
        private void OnHoverExited(HoverExitEventArgs _)     => HoverExited?.Invoke();
    }
}
