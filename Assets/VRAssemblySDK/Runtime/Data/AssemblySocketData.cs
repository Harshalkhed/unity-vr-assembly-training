using UnityEngine;

namespace VRAssemblySDK
{
    /// <summary>
    /// ScriptableObject asset that stores all configuration for a single snap socket.
    /// Created automatically by the Editor Setup tool; can be hand-authored.
    ///
    /// Stored in: Assets/VRAssemblySDK/Data/Sockets/
    /// </summary>
    [CreateAssetMenu(
        fileName = "SocketData_New",
        menuName = "VR Assembly SDK/Socket Data",
        order = 2)]
    public class AssemblySocketData : ScriptableObject
    {
        [Header("Identity")]
        public string socketID;
        public string displayName;

        [Header("Role")]
        [Tooltip("Install: the part's assembly position. Staging: a tray/table slot where a REMOVED " +
                 "part is parked (and picked up again from). Staging sockets never count as " +
                 "the part's installed position.")]
        public SocketRole role = SocketRole.Install;

        [Header("Accepted Part")]
        [Tooltip("Part ID that this socket exclusively accepts. Leave empty to accept any part.")]
        public string acceptsPartID;

        [Header("Snap Behaviour")]
        [Tooltip("World-space snap distance for proximity detection.")]
        public float snapDistance = 0.05f;

        [Tooltip("Angle tolerance (degrees) for orientation-locked snapping. 0 = ignore rotation.")]
        public float snapAngleTolerance = 30f;

        [Tooltip("Blend speed for the magnetic pull animation (units/sec).")]
        public float magneticBlendSpeed = 8f;

        [Tooltip("Axis to lock after snap. None = free.")]
        public SnapAxisLock axisLock = SnapAxisLock.None;

        [Header("Sequencing")]
        [Tooltip("When true, this socket is hidden/disabled until its prerequisite parts are placed.")]
        public bool gatedByPrerequisites = true;

        [Header("Visual")]
        [Tooltip("Ghost preview prefab to show above the socket while it awaits its part.")]
        public GameObject ghostPreviewPrefab;

        [Tooltip("Color tint when a valid part is hovering the socket.")]
        public Color validHoverColor = new Color(0.2f, 0.9f, 0.2f, 0.5f);

        [Tooltip("Color tint when an invalid part is hovering the socket.")]
        public Color invalidHoverColor = new Color(0.9f, 0.2f, 0.2f, 0.5f);
    }

    public enum SocketRole
    {
        Install = 0,
        Staging = 1
    }

    public enum SnapAxisLock
    {
        None,
        X,
        Y,
        Z,
        XY,
        XZ,
        YZ,
        XYZ
    }
}
