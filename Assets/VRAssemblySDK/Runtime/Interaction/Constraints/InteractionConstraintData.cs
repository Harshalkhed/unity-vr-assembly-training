using UnityEngine;

namespace VRAssemblySDK.Interaction.Constraints
{
    /// <summary>
    /// Phase 3A — Interaction Constraint Data
    ///
    /// ScriptableObject that configures how a part's interaction is physically constrained.
    /// Referenced by PartConstraintController. Designed to be shared across similar parts
    /// (e.g., all M6 bolts in an assembly reuse one ScrewConstraint asset).
    ///
    /// Stored in: Assets/VRAssemblySDK/Data/Constraints/
    /// </summary>
    [CreateAssetMenu(
        fileName = "ConstraintData_New",
        menuName  = "VR Assembly SDK/Interaction Constraint",
        order     = 4)]
    public class InteractionConstraintData : ScriptableObject
    {
        [Header("Type")]
        public ConstraintType constraintType = ConstraintType.Free;

        // ── Axis / Linear ─────────────────────────────────────────────────

        [Header("Axis Settings  (AxisConstrained / LinearSlide / Hinge / Screw)")]
        [Tooltip("Local axis of the InteractionPivot along which translation or rotation is permitted.")]
        public Vector3 constraintAxis = Vector3.up;

        [Tooltip("Minimum travel distance (metres) from rest position. Used by LinearSlide.")]
        public float minTravel = 0f;

        [Tooltip("Maximum travel distance (metres) from rest position. Used by LinearSlide.")]
        public float maxTravel = 0.2f;

        // ── Hinge ─────────────────────────────────────────────────────────

        [Header("Hinge Settings")]
        [Tooltip("Minimum angle (degrees) from rest rotation. Negative = clockwise.")]
        public float minAngle = -90f;

        [Tooltip("Maximum angle (degrees) from rest rotation.")]
        public float maxAngle = 90f;

        // ── Screw (bolt) ──────────────────────────────────────────────────

        [Header("Screw / Bolt Settings")]
        [Tooltip("How many millimetres the part advances per full 360° rotation (thread pitch).")]
        public float threadPitchMM = 1.25f;

        [Tooltip("Total insertion travel in millimetres before the bolt is considered seated.")]
        public float totalInsertionMM = 12f;

        // ── Damping ───────────────────────────────────────────────────────

        [Header("Damping")]
        [Tooltip("Spring force pulling the constrained transform back to the controller position." +
                 " Higher = more responsive; lower = more floaty.")]
        [Range(0f, 100f)]
        public float springStrength = 40f;

        [Tooltip("Damping applied to velocity along the constrained axis.")]
        [Range(0f, 20f)]
        public float dampingStrength = 8f;

        // ── Two-Handed ────────────────────────────────────────────────────

        [Header("Two-Handed Settings")]
        [Tooltip("When true, a second grab point on the part must be held simultaneously.")]
        public bool requiresBothHands = false;

        [Tooltip("Maximum distance (metres) between primary and secondary grab points.")]
        public float maxHandSeparation = 0.6f;
    }
}
