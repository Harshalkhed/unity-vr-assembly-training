// Sourced from VRAssemblyFactory (asset you own).
// Moved into VRAssemblySDK namespace with no logic changes.
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Filtering;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using System.Collections.Generic;

namespace VRAssemblySDK.Core
{
    /// <summary>
    /// XRI select + hover filter that gates a socket to only accept GameObjects
    /// whose Unity tag is in <see cref="targetTags"/>.
    ///
    /// Added to a socket alongside XRSocketInteractor it works as a first-class
    /// XRI filter — no interaction layers needed.  The pipeline auto-adds this
    /// and sets the tag to match the part.
    /// </summary>
    [AddComponentMenu("VR Assembly SDK/Socket Tag Filter")]
    public class SocketTagFilter : MonoBehaviour, IXRSelectFilter, IXRHoverFilter
    {
        [Tooltip("The socket will only interact with objects that have one of these tags.")]
        public List<string> targetTags = new List<string>();

        public bool canProcess => isActiveAndEnabled;

        public bool Process(IXRSelectInteractor interactor, IXRSelectInteractable interactable)
            => IsTagValid(interactable.transform);

        public bool Process(IXRHoverInteractor interactor, IXRHoverInteractable interactable)
            => IsTagValid(interactable.transform);

        private bool IsTagValid(Transform obj)
        {
            if (targetTags == null || targetTags.Count == 0) return false;
            foreach (string t in targetTags)
                if (obj.CompareTag(t)) return true;
            return false;
        }
    }
}
