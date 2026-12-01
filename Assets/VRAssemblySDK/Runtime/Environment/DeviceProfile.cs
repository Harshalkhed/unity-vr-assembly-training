using UnityEngine;

namespace VRAssemblySDK.Devices
{
    public enum DeviceClass { Quest2, Quest3, PCVR, Desktop }

    /// <summary>
    /// A target device's budgets and comfort limits (PRD 6.3: device profiles for Quest standalone, PCVR and non-VR
    /// fallback). Environment validation measures the scene once and judges it against any profile.
    ///
    /// Numeric budgets are WARNING thresholds; a value above <see cref="errorFactor"/> × budget is an ERROR.
    /// The built-in defaults are conservative engineering starting points (not measured on your content or
    /// vendor-certified): replace them with profiling results by creating profile assets
    /// (<c>VR Assembly SDK &gt; Environment &gt; Create Default Device Profile Assets</c>) and editing them.
    /// </summary>
    [CreateAssetMenu(fileName = "DeviceProfile", menuName = "VR Assembly SDK/Environment/Device Profile", order = 70)]
    public class DeviceProfile : ScriptableObject
    {
        [Header("Identity")]
        public DeviceClass deviceClass = DeviceClass.Quest2;
        public string displayName = "Meta Quest 2";
        [Tooltip("Frame rate this profile must hold (PRD: 72 Quest 2, 90 Quest 3 / PCVR).")]
        public int targetFps = 72;

        [Header("Geometry & draw cost")]
        [Tooltip("Triangles of all enabled renderers in the scene (an upper bound: nothing is culled).")]
        public int trianglesBudget = 250000;
        [Tooltip("Enabled renderers × material slots — a proxy for draw calls before batching.")]
        public int drawCallsBudget = 150;
        public int dynamicRigidbodiesBudget = 100;
        [Tooltip("Non-convex MeshColliders are expensive; keep few.")]
        public int nonConvexMeshCollidersBudget = 5;

        [Header("Lighting")]
        [Tooltip("Additional (point/spot) lights that are not fully baked.")]
        public int realtimeAdditionalLightsBudget = 4;
        [Tooltip("…of those, how many cast realtime shadows. Each is a costly extra shadow pass.")]
        public int shadowedAdditionalLightsBudget = 1;
        public int realtimeReflectionProbesBudget = 0;
        [Tooltip("Maximum QualitySettings shadow distance (metres).")]
        public float shadowDistanceMax = 30f;

        [Header("Textures")]
        [Tooltip("Estimated texture memory of everything the scene's materials reference (MB).")]
        public float textureMemoryBudgetMB = 256f;
        public int textureSizeMax = 2048;

        [Header("Rendering")]
        [Tooltip("Highest MSAA sample count (1, 2, 4, 8).")]
        public int msaaMax = 4;
        public float renderScaleMax = 1.0f;

        [Header("Comfort & reach (standing learner, metres)")]
        [Tooltip("Within arm's reach without stepping.")]
        public float reachComfort = 0.9f;
        [Tooltip("Interaction targets further than this from the start position need real walking.")]
        public float walkRadius = 4f;
        public float interactionMinHeight = 0.35f;
        public float interactionMaxHeight = 1.85f;
        [Tooltip("A removed part's tray slot further than this from its install socket is a long carry.")]
        public float stagingMaxDistance = 3f;
        [Tooltip("Procedure board distance from the learner (spec: 1.2–1.8 m).")]
        public Vector2 boardDistanceRange = new Vector2(0.9f, 2.5f);
        [Tooltip("Used to estimate the floor when the camera is not under an XR rig.")]
        public float eyeHeight = 1.6f;

        [Header("Severity")]
        [Tooltip("A numeric budget exceeded by more than this factor is an Error instead of a Warning.")]
        [Min(1f)] public float errorFactor = 2f;

        // ── Built-in defaults ─────────────────────────────────────────────

        /// <summary>A fresh in-memory profile with the documented defaults for <paramref name="device"/>.</summary>
        public static DeviceProfile CreateDefault(DeviceClass device)
        {
            var p = CreateInstance<DeviceProfile>();
            p.hideFlags = HideFlags.HideAndDontSave;
            p.deviceClass = device;

            switch (device)
            {
                case DeviceClass.Quest2:
                    p.displayName = "Meta Quest 2"; p.targetFps = 72;
                    p.trianglesBudget = 250000; p.drawCallsBudget = 150; p.dynamicRigidbodiesBudget = 100; p.nonConvexMeshCollidersBudget = 5;
                    p.realtimeAdditionalLightsBudget = 4; p.shadowedAdditionalLightsBudget = 1; p.realtimeReflectionProbesBudget = 0; p.shadowDistanceMax = 30f;
                    p.textureMemoryBudgetMB = 256f; p.textureSizeMax = 2048; p.msaaMax = 4; p.renderScaleMax = 1.0f;
                    break;
                case DeviceClass.Quest3:
                    p.displayName = "Meta Quest 3"; p.targetFps = 90;
                    p.trianglesBudget = 500000; p.drawCallsBudget = 250; p.dynamicRigidbodiesBudget = 150; p.nonConvexMeshCollidersBudget = 8;
                    p.realtimeAdditionalLightsBudget = 6; p.shadowedAdditionalLightsBudget = 2; p.realtimeReflectionProbesBudget = 0; p.shadowDistanceMax = 40f;
                    p.textureMemoryBudgetMB = 512f; p.textureSizeMax = 2048; p.msaaMax = 4; p.renderScaleMax = 1.2f;
                    break;
                case DeviceClass.PCVR:
                    p.displayName = "PC VR"; p.targetFps = 90;
                    p.trianglesBudget = 2000000; p.drawCallsBudget = 1500; p.dynamicRigidbodiesBudget = 400; p.nonConvexMeshCollidersBudget = 30;
                    p.realtimeAdditionalLightsBudget = 16; p.shadowedAdditionalLightsBudget = 8; p.realtimeReflectionProbesBudget = 2; p.shadowDistanceMax = 100f;
                    p.textureMemoryBudgetMB = 2048f; p.textureSizeMax = 4096; p.msaaMax = 4; p.renderScaleMax = 1.5f;
                    break;
                default:
                    p.displayName = "Desktop (non-VR fallback)"; p.targetFps = 60;
                    p.trianglesBudget = 3000000; p.drawCallsBudget = 2000; p.dynamicRigidbodiesBudget = 600; p.nonConvexMeshCollidersBudget = 50;
                    p.realtimeAdditionalLightsBudget = 32; p.shadowedAdditionalLightsBudget = 16; p.realtimeReflectionProbesBudget = 4; p.shadowDistanceMax = 150f;
                    p.textureMemoryBudgetMB = 4096f; p.textureSizeMax = 8192; p.msaaMax = 8; p.renderScaleMax = 2.0f;
                    break;
            }
            p.name = "[SDK] Default " + p.displayName;
            return p;
        }

        public static DeviceProfile[] CreateAllDefaults() =>
            new[] { CreateDefault(DeviceClass.Quest2), CreateDefault(DeviceClass.Quest3), CreateDefault(DeviceClass.PCVR), CreateDefault(DeviceClass.Desktop) };
    }
}
