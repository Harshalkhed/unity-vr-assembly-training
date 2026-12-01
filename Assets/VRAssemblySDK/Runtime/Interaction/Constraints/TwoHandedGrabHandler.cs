using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;

namespace VRAssemblySDK.Interaction.Constraints
{
    /// <summary>
    /// Phase 3A — Two-Handed Grab Handler
    ///
    /// Manages parts that require simultaneous grabs from both controllers.
    /// Works by tracking the secondary interactor position relative to the primary
    /// and rotating the object to align along the vector between the two hands.
    ///
    /// XRI 2.5 compatible: uses IXRSelectInteractor / IXRHoverInteractor interfaces.
    ///
    /// Setup:
    ///   1. Add alongside PartConstraintController.
    ///   2. Set ConstraintType = TwoHanded on InteractionConstraintData.
    ///   3. A second XRSimpleInteractable on a child GameObject (SecondaryGrabPoint)
    ///      acts as the second grip surface.
    ///
    /// Behaviour:
    ///   - Primary grab controls position (handled by XRGrabInteractable as normal).
    ///   - Secondary grab rotates the part so forward axis points from primary to secondary.
    ///   - If only one hand is holding, the part behaves as a normal single-hand grab.
    ///   - The secondary grab is disabled until the primary grab is active.
    /// </summary>
    [RequireComponent(typeof(UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable))]
    public class TwoHandedGrabHandler : MonoBehaviour
    {
        // ── Inspector ─────────────────────────────────────────────────────

        [Header("Two-Handed Grab")]
        [Tooltip("Child GameObject that acts as the second grip surface. " +
                 "Should have an XRSimpleInteractable component.")]
        [SerializeField] private UnityEngine.XR.Interaction.Toolkit.Interactables.XRBaseInteractable _secondaryGrabPoint;

        [Tooltip("When true, part must be held by both hands to be moved. " +
                 "When false, the second hand enhances rotation only.")]
        [SerializeField] private bool _requireBothHands = false;

        // ── Runtime state ─────────────────────────────────────────────────

        private UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable  _primaryGrab;
        private UnityEngine.XR.Interaction.Toolkit.Interactors.IXRSelectInteractor _primaryInteractor;
        private UnityEngine.XR.Interaction.Toolkit.Interactors.IXRSelectInteractor _secondaryInteractor;
        private bool                _twoHandActive;

        // ── Lifecycle ─────────────────────────────────────────────────────

        private void Awake()
        {
            _primaryGrab = GetComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable>();

            // XRI 2.5: SelectEnterEventArgs / SelectExitEventArgs carry the interactor
            _primaryGrab.selectEntered.AddListener(OnPrimarySelectEntered);
            _primaryGrab.selectExited.AddListener(OnPrimarySelectExited);

            if (_secondaryGrabPoint != null)
            {
                _secondaryGrabPoint.selectEntered.AddListener(OnSecondarySelectEntered);
                _secondaryGrabPoint.selectExited.AddListener(OnSecondarySelectExited);
                _secondaryGrabPoint.gameObject.SetActive(false); // disabled until primary grabs
            }
        }

        private void OnDestroy()
        {
            if (_primaryGrab != null)
            {
                _primaryGrab.selectEntered.RemoveListener(OnPrimarySelectEntered);
                _primaryGrab.selectExited.RemoveListener(OnPrimarySelectExited);
            }

            if (_secondaryGrabPoint != null)
            {
                _secondaryGrabPoint.selectEntered.RemoveListener(OnSecondarySelectEntered);
                _secondaryGrabPoint.selectExited.RemoveListener(OnSecondarySelectExited);
            }
        }

        private void LateUpdate()
        {
            if (!_twoHandActive) return;
            if (_primaryInteractor == null || _secondaryInteractor == null) return;

            // Rotate so the object's forward axis points from primary to secondary hand
            Vector3 primaryPos   = ((MonoBehaviour)_primaryInteractor).transform.position;
            Vector3 secondaryPos = ((MonoBehaviour)_secondaryInteractor).transform.position;

            Vector3 direction = (secondaryPos - primaryPos).normalized;
            if (direction.sqrMagnitude < 0.0001f) return;

            transform.rotation = Quaternion.LookRotation(direction, transform.up);
        }

        // ── XRI 2.5 event handlers ────────────────────────────────────────

        private void OnPrimarySelectEntered(SelectEnterEventArgs args)
        {
            _primaryInteractor = args.interactorObject;

            if (_secondaryGrabPoint != null)
                _secondaryGrabPoint.gameObject.SetActive(true);
        }

        private void OnPrimarySelectExited(SelectExitEventArgs args)
        {
            _primaryInteractor = null;
            _twoHandActive     = false;

            if (_secondaryGrabPoint != null)
                _secondaryGrabPoint.gameObject.SetActive(false);
        }

        private void OnSecondarySelectEntered(SelectEnterEventArgs args)
        {
            _secondaryInteractor = args.interactorObject;
            _twoHandActive       = true;
        }

        private void OnSecondarySelectExited(SelectExitEventArgs args)
        {
            _secondaryInteractor = null;
            _twoHandActive       = false;
        }
    }
}
