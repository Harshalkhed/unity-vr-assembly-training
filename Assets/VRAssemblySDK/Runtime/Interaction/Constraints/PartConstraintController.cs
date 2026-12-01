using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using VRAssemblySDK.Interaction.Anchors;

namespace VRAssemblySDK.Interaction.Constraints
{
    /// <summary>
    /// Phase 3A — Part Constraint Controller
    ///
    /// Enforces the interaction constraint defined in InteractionConstraintData
    /// for a grabbed part. Runs in LateUpdate to apply corrections after XRI
    /// has already moved the object this frame.
    ///
    /// Architecture:
    ///   - Does NOT modify Rigidbody velocity directly (avoids physics instability).
    ///   - Reads the pivot from PartAnchorSystem.InteractionPivot.
    ///   - Projects the XRI-driven world position onto the constraint manifold.
    ///   - Applies the corrected transform via Transform, keeping Rigidbody kinematic
    ///     during grab (XRGrabInteractable with MovementType.Kinematic).
    ///
    /// Supported constraints:
    ///   Free           → pass-through (no correction).
    ///   AxisConstrained → clamp position to pivot axis line.
    ///   RotationalOnly  → lock position to pivot; allow rotation.
    ///   LinearSlide     → axis-clamped translation with min/max travel.
    ///   Hinge           → single-axis rotation with angle limits.
    ///   Screw           → coupled rotation + linear advance (thread pitch).
    ///   TwoHanded       → delegated to TwoHandedGrabHandler.
    /// </summary>
    [RequireComponent(typeof(PartAnchorSystem))]
    public class PartConstraintController : MonoBehaviour
    {
        // ── Inspector ─────────────────────────────────────────────────────

        [SerializeField] private InteractionConstraintData _constraintData;

        // ── Runtime state ─────────────────────────────────────────────────

        private PartAnchorSystem    _anchors;
        private UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable  _grab;
        private bool                _isGrabbed;

        // Screw / hinge tracking
        private float _accumulatedAngle;    // degrees since grab began
        private float _accumulatedTravel;   // metres since grab began
        private Quaternion _grabStartRotation;
        private Vector3    _grabStartPosition;

        // ── Lifecycle ─────────────────────────────────────────────────────

        private void Awake()
        {
            _anchors = GetComponent<PartAnchorSystem>();
            _grab    = GetComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable>();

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

        // ── Grab events ───────────────────────────────────────────────────

        private void OnSelectEntered(UnityEngine.XR.Interaction.Toolkit.SelectEnterEventArgs args) => OnGrabStart();
        private void OnSelectExited(UnityEngine.XR.Interaction.Toolkit.SelectExitEventArgs args) => OnGrabEnd();

        private void OnGrabStart()
        {
            _isGrabbed          = true;
            _accumulatedAngle   = 0f;
            _accumulatedTravel  = 0f;
            _grabStartRotation  = transform.rotation;
            _grabStartPosition  = transform.position;
        }

        private void OnGrabEnd()
        {
            _isGrabbed = false;
        }

        // ── Per-frame constraint enforcement ──────────────────────────────

        private void LateUpdate()
        {
            if (!_isGrabbed || _constraintData == null) return;
            if (_constraintData.constraintType == ConstraintType.Free) return;
            if (_constraintData.constraintType == ConstraintType.TwoHanded) return; // handled elsewhere

            var pivot   = _anchors.InteractionPivot;
            var pivotPos = pivot != null ? pivot.position : _grabStartPosition;
            var axisWorld = pivot != null
                ? pivot.TransformDirection(_constraintData.constraintAxis.normalized)
                : _constraintData.constraintAxis.normalized;

            switch (_constraintData.constraintType)
            {
                case ConstraintType.AxisConstrained:
                    ApplyAxisConstraint(pivotPos, axisWorld, _constraintData.minTravel, _constraintData.maxTravel);
                    break;

                case ConstraintType.RotationalOnly:
                    transform.position = pivotPos;
                    break;

                case ConstraintType.LinearSlide:
                    ApplyLinearSlide(pivotPos, axisWorld);
                    break;

                case ConstraintType.Hinge:
                    ApplyHinge(pivotPos, axisWorld);
                    break;

                case ConstraintType.Screw:
                    ApplyScrew(pivotPos, axisWorld);
                    break;
            }
        }

        // ── Constraint implementations ────────────────────────────────────

        /// <summary>Projects the current position onto the constraint axis line through pivot.</summary>
        private void ApplyAxisConstraint(Vector3 pivotPos, Vector3 axisWorld, float min, float max)
        {
            var delta      = transform.position - pivotPos;
            var projection = Vector3.Dot(delta, axisWorld);
            projection     = Mathf.Clamp(projection, min, max);
            transform.position = pivotPos + axisWorld * projection;
        }

        private void ApplyLinearSlide(Vector3 pivotPos, Vector3 axisWorld)
        {
            ApplyAxisConstraint(pivotPos, axisWorld, _constraintData.minTravel, _constraintData.maxTravel);
            // Lock rotation to start rotation
            transform.rotation = _grabStartRotation;
        }

        private void ApplyHinge(Vector3 pivotPos, Vector3 axisWorld)
        {
            // Keep position at pivot
            transform.position = pivotPos;

            // Decompose current rotation delta around the hinge axis
            var deltaRot    = transform.rotation * Quaternion.Inverse(_grabStartRotation);
            deltaRot.ToAngleAxis(out float angle, out Vector3 axis);

            // Ensure angle is on correct side of axis
            if (Vector3.Dot(axis, axisWorld) < 0f) { axis = -axis; angle = -angle; }

            // Clamp
            float clamped = Mathf.Clamp(angle, _constraintData.minAngle, _constraintData.maxAngle);
            transform.rotation = Quaternion.AngleAxis(clamped, axisWorld) * _grabStartRotation;
        }

        private void ApplyScrew(Vector3 pivotPos, Vector3 axisWorld)
        {
            // 1. Compute rotation delta
            var deltaRot = transform.rotation * Quaternion.Inverse(_grabStartRotation);
            deltaRot.ToAngleAxis(out float angle, out Vector3 axis);
            if (Vector3.Dot(axis, axisWorld) < 0f) { axis = -axis; angle = -angle; }

            // 2. Derive linear travel from rotation (pitch formula: travel = angle/360 * pitch)
            float pitchM = _constraintData.threadPitchMM * 0.001f;
            float totalM = _constraintData.totalInsertionMM * 0.001f;

            _accumulatedAngle = angle;
            float travel = (_accumulatedAngle / 360f) * pitchM;
            travel = Mathf.Clamp(travel, 0f, totalM);

            // 3. Apply
            transform.rotation = Quaternion.AngleAxis(_accumulatedAngle, axisWorld) * _grabStartRotation;
            transform.position = _grabStartPosition + axisWorld * travel;
        }

        // ── Public API ────────────────────────────────────────────────────

        /// <summary>Current travel along constraint axis in metres (LinearSlide / Screw).</summary>
        public float AccumulatedTravel => _accumulatedTravel;

        /// <summary>Current rotation delta in degrees (Hinge / Screw).</summary>
        public float AccumulatedAngle => _accumulatedAngle;

        /// <summary>True when a screw/linear constraint has reached full insertion.</summary>
        public bool IsFullyInserted
        {
            get
            {
                if (_constraintData == null) return false;
                float totalM = _constraintData.totalInsertionMM * 0.001f;
                return _accumulatedTravel >= totalM - 0.0001f;
            }
        }
    }
}
