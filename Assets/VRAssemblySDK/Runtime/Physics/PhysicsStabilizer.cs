using System.Collections;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;

namespace VRAssemblySDK.Physics
{
    /// <summary>
    /// Phase 3A — Physics Stabilizer
    ///
    /// Addresses the most common physics instabilities in XR assembly interactions:
    ///
    ///   1. Snap jitter — part oscillates around snap transform immediately after snapping.
    ///   2. Kinematic transition popping — visible position jump when Rigidbody.isKinematic
    ///      switches during a snap event.
    ///   3. Collision tunneling — fast-moving grabbed parts pass through thin geometry.
    ///   4. Stack instability — snapped parts wobbling under gravity when nested.
    ///
    /// Strategy:
    ///   - On snap: run a short "settle" coroutine that smoothly interpolates the part
    ///     to its final snap transform over a configurable duration, then freezes it.
    ///   - During grab: set Rigidbody.collisionDetectionMode to Continuous while moving
    ///     fast, revert to Discrete when slow (Quest performance budget).
    ///   - After snap: set all child Rigidbodies of nested parts to Sleeping.
    ///
    /// XRI 2.5 compatible: uses named methods for all event subscriptions.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class PhysicsStabilizer : MonoBehaviour
    {
        // ── Inspector ─────────────────────────────────────────────────────

        [Header("Snap Settle")]
        [Tooltip("Duration of the smooth interpolation applied after a snap. 0 = instant.")]
        [SerializeField] private float _settleSeconds = 0.08f;

        [Header("Collision Detection Switching")]
        [Tooltip("Speed threshold (m/s) above which Continuous collision detection is used.")]
        [SerializeField] private float _continuousSpeedThreshold = 1.5f;

        // ── Runtime state ─────────────────────────────────────────────────

        private Rigidbody          _rb;
        private UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable _grab;
        private bool               _isGrabbed;
        private bool               _isSettling;
        private Vector3            _prevPosition;

        // ── Lifecycle ─────────────────────────────────────────────────────

        private void Awake()
        {
            _rb           = GetComponent<Rigidbody>();
            _grab         = GetComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable>();
            _prevPosition = transform.position;

            if (_grab != null)
            {
                _grab.selectEntered.AddListener(OnSelectEntered);
                _grab.selectExited.AddListener(OnSelectExited);
            }
        }

        private void OnDestroy()
        {
            if (_grab != null)
            {
                _grab.selectEntered.RemoveListener(OnSelectEntered);
                _grab.selectExited.RemoveListener(OnSelectExited);
            }
        }

        // ── XRI 2.5 event handlers ────────────────────────────────────────

        private void OnSelectEntered(SelectEnterEventArgs args)
        {
            _isGrabbed = true;
        }

        private void OnSelectExited(SelectExitEventArgs args)
        {
            _isGrabbed = false;
            _rb.collisionDetectionMode = CollisionDetectionMode.Discrete;
        }

        // ── Per-frame ─────────────────────────────────────────────────────

        private void FixedUpdate()
        {
            if (_isSettling) return;

            if (_isGrabbed)
                UpdateCollisionDetection();

            _prevPosition = transform.position;
        }

        private void UpdateCollisionDetection()
        {
            float speed = (transform.position - _prevPosition).magnitude / Time.fixedDeltaTime;

            _rb.collisionDetectionMode = speed > _continuousSpeedThreshold
                ? CollisionDetectionMode.ContinuousSpeculative
                : CollisionDetectionMode.Discrete;
        }

        // ── Snap stabilisation ────────────────────────────────────────────

        /// <summary>
        /// Called by AssemblySocket.AcceptPart() to smoothly move the part
        /// into its final snapped position before freezing it kinematic.
        /// </summary>
        public void BeginSnapSettle(Transform snapTarget, System.Action onComplete = null)
        {
            if (_isSettling)
            {
                StopAllCoroutines();
                _isSettling = false;
            }

            if (_settleSeconds <= 0f)
            {
                ApplyFinalSnap(snapTarget);
                onComplete?.Invoke();
                return;
            }

            StartCoroutine(SettleCoroutine(snapTarget, onComplete));
        }

        private IEnumerator SettleCoroutine(Transform snapTarget, System.Action onComplete)
        {
            _isSettling = true;
            _rb.isKinematic = true;

            float elapsed  = 0f;
            var startPos   = transform.position;
            var startRot   = transform.rotation;

            while (elapsed < _settleSeconds)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.SmoothStep(0f, 1f, elapsed / _settleSeconds);

                transform.SetPositionAndRotation(
                    Vector3.Lerp(startPos, snapTarget.position, t),
                    Quaternion.Slerp(startRot, snapTarget.rotation, t));

                yield return null;
            }

            ApplyFinalSnap(snapTarget);
            _isSettling = false;
            onComplete?.Invoke();
        }

        private void ApplyFinalSnap(Transform snapTarget)
        {
            transform.SetPositionAndRotation(snapTarget.position, snapTarget.rotation);
            _rb.isKinematic             = true;
            _rb.linearVelocity          = Vector3.zero;
            _rb.angularVelocity         = Vector3.zero;
            _rb.collisionDetectionMode  = CollisionDetectionMode.Discrete;

            // Sleep any nested Rigidbodies to prevent stack instability
            foreach (var child in GetComponentsInChildren<Rigidbody>())
            {
                if (child == _rb) continue;
                child.isKinematic = true;
            }
        }

        // ── Public API ────────────────────────────────────────────────────

        public bool IsSettling => _isSettling;
    }
}
