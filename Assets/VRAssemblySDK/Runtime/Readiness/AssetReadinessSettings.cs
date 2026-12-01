using UnityEngine;

namespace VRAssemblySDK.Readiness
{
    /// <summary>
    /// Thresholds for the asset readiness report (PRD 6.2). Every value is a DEFAULT chosen for Quest-class
    /// standalone training content — conservative on purpose — and is meant to be tuned per project, later per
    /// device profile. Create an asset to override; with none assigned the defaults below apply.
    /// </summary>
    [CreateAssetMenu(fileName = "AssetReadinessSettings", menuName = "VR Assembly SDK/Assets/Readiness Settings", order = 60)]
    public class AssetReadinessSettings : ScriptableObject
    {
        [Header("Units — part world size (metres)")]
        [Tooltip("Smaller than this is probably a unit mistake (e.g. millimetres imported as metres).")]
        public float minPartSize = 0.01f;
        [Tooltip("Larger than this is probably a unit mistake (e.g. centimetres/millimetres imported as metres).")]
        public float maxPartSize = 5f;

        [Header("Scale")]
        [Tooltip("Axis ratio above which a scale counts as non-uniform (skews sockets and snapped parts).")]
        public float nonUniformTolerance = 1.001f;
        [Tooltip("World scale within this of 1 counts as 'unit scale'.")]
        public float unitScaleTolerance = 0.001f;

        [Header("Pivots")]
        [Tooltip("Pivot-to-geometry distance / part size above which a pivot is flagged as information (normal for CAD).")]
        public float pivotInfoRatio = 0.75f;
        [Tooltip("…above which it is flagged as a warning (probably wrong).")]
        public float pivotWarnRatio = 3f;

        [Header("Geometry budget")]
        public int trianglesPerPartWarn = 20000;
        public int trianglesPerPartError = 100000;
        public int trianglesTotalWarn = 150000;
        public int trianglesTotalError = 400000;
        [Tooltip("Parts above this are fine for the SDK (500+ supported) but worth knowing about.")]
        public int partCountInfo = 500;

        [Header("Materials & textures")]
        public int maxMaterialsPerPart = 4;
        public int textureSizeWarn = 2048;
        public int textureSizeError = 4096;

        [Header("Colliders & hierarchy")]
        public int maxCollidersPerPart = 8;
        public int maxHierarchyDepth = 12;

        private static AssetReadinessSettings _default;

        /// <summary>Returns <paramref name="settings"/>, or a shared default instance when null.</summary>
        public static AssetReadinessSettings Resolve(AssetReadinessSettings settings)
        {
            if (settings != null) return settings;
            if (_default == null)
            {
                _default = CreateInstance<AssetReadinessSettings>();
                _default.name = "[SDK] DefaultAssetReadinessSettings";
                _default.hideFlags = HideFlags.HideAndDontSave;
            }
            return _default;
        }
    }
}
