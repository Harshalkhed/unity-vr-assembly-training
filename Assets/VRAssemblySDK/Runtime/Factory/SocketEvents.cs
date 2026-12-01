// Sourced from VRAssemblyFactory (asset you own).
// Integrated into VRAssemblySDK: subscribes to AssemblySocket events instead of
// raw XRSocketInteractor so the SDK state machine stays in sync.
using System.Collections;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace VRAssemblySDK.Core
{
    /// <summary>
    /// Handles the physical locking of a part once it snaps into a socket.
    ///
    /// What it does (from VRAssemblyFactory):
    ///   1. Waits one frame after snap for XRI to finish its selection bookkeeping.
    ///   2. Parents the part under the socket transform.
    ///   3. Adds a fully-locked ConfigurableJoint connecting the part to the
    ///      assembly root's Rigidbody — this prevents physics drift over time.
    ///   4. Disables collision between the part and the root so they don't fight.
    ///   5. Marks the socket inactive (socketActive = false) so it can't accept
    ///      another part.
    ///   6. Plays an optional snap audio clip.
    ///
    /// FBX MESH NOTE:
    ///   FBX parts often have a child "Mesh" GameObject holding the MeshFilter.
    ///   <see cref="DisableInterCollision"/> searches the full hierarchy for
    ///   colliders rather than only the root, so FBX-imported parts work correctly.
    /// </summary>
    [RequireComponent(typeof(XRSocketInteractor))]
    [AddComponentMenu("VR Assembly SDK/Socket Events")]
    public class SocketEvents : MonoBehaviour
    {
        [Tooltip("Snap sound played when a part is socketed.")]
        public AudioClip onSocketedAudioClip;

        public UnityEvent<SelectEnterEventArgs> onSocketedEvent = new UnityEvent<SelectEnterEventArgs>();

        private XRSocketInteractor _socket;

        private void Start()
        {
            _socket = GetComponent<XRSocketInteractor>();
            _socket.selectEntered.AddListener(OnSocketed);
            _socket.selectEntered.AddListener(args => StartCoroutine(LockSocketedObject(args)));
        }

        private void OnSocketed(SelectEnterEventArgs args)
        {
            onSocketedEvent.Invoke(args);
            if (onSocketedAudioClip)
                gameObject.AddComponent<AudioSource>().PlayOneShot(onSocketedAudioClip);
        }

        private IEnumerator LockSocketedObject(SelectEnterEventArgs args)
        {
            // The interactable we just snapped
            var interactable = _socket.GetOldestInteractableSelected();
            if (interactable == null) yield break;

            GameObject ob = interactable.transform.gameObject;

            yield return null; // wait a frame for XRI to finish bookkeeping

            // Skip if already locked by a previous snap
            if (ob.GetComponent<ConfigurableJoint>()) yield break;

            // Parent as soon as user releases (VRAssemblyFactory pattern)
            interactable.selectExited.AddListener(exitArgs =>
            {
                if (ob != null)
                    ob.transform.SetParent(transform, worldPositionStays: true);
            });

            // Disable physics collision between this part and the assembly root
            DisableInterCollision(ob);

            yield return null; // wait for joint setup

            // Lock in place with a ConfigurableJoint (VRAssemblyFactory SetupJoint)
            SetupJoint(ob);

            // Socket done — deactivate so nothing else can snap here
            _socket.socketActive = false;

            yield return null; // wait for socket to stop affecting rb (XRI 3.2+ bug)

            var rb = ob.GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.isKinematic = false;
                rb.useGravity  = true;

                // Reduce mass to prevent center-of-mass fighting (VRAssemblyFactory)
                var rootRb = transform.parent?.GetComponent<Rigidbody>();
                if (rootRb != null)
                    rb.mass = rootRb.mass / 10f;
            }
        }

        private void SetupJoint(GameObject ob)
        {
            var rootRb = transform.parent?.GetComponent<Rigidbody>();
            if (rootRb == null)
            {
                UnityEngine.Debug.LogWarning($"[VRAssemblySDK] SocketEvents on '{name}': parent has no " +
                                 "Rigidbody. ConfigurableJoint will not be connected. Add a " +
                                 "Rigidbody to the assembly root.");
                return;
            }

            var j = ob.AddComponent<ConfigurableJoint>();
            j.angularXMotion  = ConfigurableJointMotion.Locked;
            j.angularYMotion  = ConfigurableJointMotion.Locked;
            j.angularZMotion  = ConfigurableJointMotion.Locked;
            j.xMotion         = ConfigurableJointMotion.Locked;
            j.yMotion         = ConfigurableJointMotion.Locked;
            j.zMotion         = ConfigurableJointMotion.Locked;
            j.projectionMode  = JointProjectionMode.PositionAndRotation;
            j.projectionAngle = 0f;
            j.projectionDistance = 0f;
            j.connectedBody   = rootRb;
        }

        /// <summary>
        /// Disables collision between the snapped part and the assembly root.
        /// Searches the FULL hierarchy of both — required for FBX imports where
        /// the collider lives on a child "Mesh" GO rather than the root.
        /// </summary>
        private void DisableInterCollision(GameObject ob)
        {
            var partColliders = ob.GetComponentsInChildren<Collider>();
            var rootColliders = transform.parent?.GetComponentsInChildren<Collider>();

            if (partColliders == null || rootColliders == null) return;

            foreach (var partCol in partColliders)
                foreach (var rootCol in rootColliders)
                    if (partCol != rootCol)
                        UnityEngine.Physics.IgnoreCollision(partCol, rootCol, true);
        }
    }
}
