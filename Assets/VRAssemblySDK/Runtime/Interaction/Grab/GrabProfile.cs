using UnityEngine;


namespace VRAssemblySDK.Interaction.Grab
{
    /// <summary>
    /// Phase 3A — Grab Profile
    ///
    /// ScriptableObject that encapsulates all per-part grab tuning parameters.
    /// A single profile asset can be shared across all bolts, all panels, etc.,
    /// preventing per-part data duplication across a 500-part assembly.
    ///
    /// Applied at runtime by GrabProfileApplicator.
    ///
    /// Stored in: Assets/VRAssemblySDK/Data/GrabProfiles/
    /// </summary>
    [CreateAssetMenu(
        fileName = "GrabProfile_New",
        menuName  = "VR Assembly SDK/Grab Profile",
        order     = 6)]
    public class GrabProfile : ScriptableObject
    {
        [Header("XR Grab Movement")]
        [Tooltip("Kinematic = snapping movement (Quest-safe, no physics solver overhead).\n" +
                 "VelocityTracking = physics-driven (more realistic, higher CPU cost).")]
        public UnityEngine.XR.Interaction.Toolkit.Interactables.XRBaseInteractable.MovementType movementType =
            UnityEngine.XR.Interaction.Toolkit.Interactables.XRBaseInteractable.MovementType.Kinematic;

        [Header("Tracking")]
        [Tooltip("Smoothing applied to position tracking. 0 = instant, 1 = very smooth/laggy.")]
        [Range(0f, 1f)]
        public float positionSmoothing = 0.1f;

        [Tooltip("Smoothing applied to rotation tracking.")]
        [Range(0f, 1f)]
        public float rotationSmoothing = 0.1f;

        [Header("Throw Velocity")]
        [Tooltip("Multiplier applied to controller throw velocity when releasing.")]
        [Range(0f, 3f)]
        public float throwVelocityScale  = 1.0f;

        [Tooltip("Multiplier applied to controller throw angular velocity when releasing.")]
        [Range(0f, 3f)]
        public float throwAngularScale   = 1.0f;

        [Tooltip("Maximum throw speed cap (m/s). Prevents industrial parts flying across rooms.")]
        public float maxThrowSpeed       = 4f;

        [Header("Grab Feedback")]
        [Tooltip("Haptic amplitude (0-1) played on grab.")]
        [Range(0f, 1f)]
        public float grabHapticAmplitude = 0.3f;

        [Tooltip("Haptic duration in seconds.")]
        public float grabHapticDuration  = 0.05f;

        [Header("Two-Hand")]
        [Tooltip("When true this profile expects TwoHandedGrabHandler to be present.")]
        public bool isTwoHanded = false;

        [Header("Weight Simulation")]
        [Tooltip("When true, position smoothing is increased proportionally to part mass " +
                 "to simulate carry weight on heavy industrial parts.")]
        public bool simulateWeight = false;

        [Tooltip("Reference mass (kg) at which the base smoothing values apply.")]
        public float referenceMass = 0.5f;
    }
}
