using UnityEngine;

namespace VRAssemblySDK
{
    /// <summary>
    /// Project-wide SDK settings ScriptableObject.
    ///
    /// Create one via: Assets > Create > VR Assembly SDK > SDK Settings
    /// Place it at: Assets/VRAssemblySDK/Resources/VRAssemblySDKSettings.asset
    ///
    /// The Resources path allows runtime loading without an Addressables dependency.
    /// Accessed via the static Instance property throughout the SDK.
    /// </summary>
    [CreateAssetMenu(
        fileName = "VRAssemblySDKSettings",
        menuName  = "VR Assembly SDK/SDK Settings",
        order     = 10)]
    public class VRAssemblySDKSettings : ScriptableObject
    {
        private const string ResourcePath = "VRAssemblySDKSettings";

        private static VRAssemblySDKSettings _instance;

        /// <summary>
        /// Singleton loaded from Resources. Returns null if no settings asset exists.
        /// Create one via the menu item above and place it in a Resources folder.
        /// </summary>
        public static VRAssemblySDKSettings Instance
        {
            get
            {
                if (_instance == null)
                    _instance = Resources.Load<VRAssemblySDKSettings>(ResourcePath);
                return _instance;
            }
        }

        [Header("Snap Defaults")]
        [Tooltip("Maximum distance (metres) a part can be from a socket to snap.")]
        public float defaultSnapDistance   = 0.05f;

        [Tooltip("Maximum angular deviation (degrees) allowed for a snap to succeed.")]
        public float defaultAngleTolerance = 30f;

        [Tooltip("Speed at which snapping parts blend toward the socket transform.")]
        public float magneticBlendSpeed    = 8f;

        [Header("Physics")]
        [Tooltip("Physics solver iterations during snapping. Higher = more stable but heavier.")]
        public int   snapPhysicsIterations = 8;

        [Tooltip("Default Rigidbody mass assigned to parts without explicit mass data.")]
        public float rigidbodyDefaultMass  = 0.5f;

        [Header("Layers")]
        [Tooltip("Layer used for assemblable part colliders. Must match Physics settings.")]
        public int partLayer   = 8;

        [Tooltip("Layer used for socket trigger volumes. Must match Physics settings.")]
        public int socketLayer = 9;

        [Header("Debug")]
        [Tooltip("Enable scene-view gizmos for parts and sockets.")]
        public bool showDebugGizmos     = true;

        [Tooltip("Log every state machine transition to the Unity Console.")]
        public bool logStateTransitions = false;

#if UNITY_EDITOR
        private void OnValidate()
        {
            if (defaultSnapDistance < 0f) defaultSnapDistance = 0f;
            if (defaultAngleTolerance < 0f || defaultAngleTolerance > 180f)
                defaultAngleTolerance = Mathf.Clamp(defaultAngleTolerance, 0f, 180f);
        }
#endif
    }
}
