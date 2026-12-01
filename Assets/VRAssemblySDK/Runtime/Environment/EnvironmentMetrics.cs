using System.Collections.Generic;
using UnityEngine;

namespace VRAssemblySDK.Devices
{
    public enum TargetKind { Part, InstallSocket, TraySlot, Board }

    /// <summary>Something the learner must reach or look at, with where it is.</summary>
    public sealed class EnvironmentTarget
    {
        public string Name;
        public TargetKind Kind;
        public Vector3 Position;
        public string PairedWith;          // tray slot → the install socket of the same part
        public Vector3 PairedPosition;
        public bool HasPair;
    }

    /// <summary>
    /// A plain snapshot of everything environment validation judges. Measured ONCE from the scene
    /// (<see cref="EnvironmentMeasurer"/>), then evaluated against any number of device profiles — and constructible
    /// by hand, so every rule is unit-testable without building a scene.
    /// </summary>
    public sealed class EnvironmentMetrics
    {
        // Geometry & draw cost
        public long Triangles;
        public int Renderers, MaterialSlots, SkinnedMeshes, DynamicRigidbodies, NonConvexMeshColliders;

        // Lighting
        public int RealtimeAdditionalLights, ShadowedAdditionalLights, RealtimeReflectionProbes, TotalLights;

        // Textures (estimate from the editor/platform format actually in memory)
        public float TextureMemoryMB;
        public readonly List<KeyValuePair<string, int>> TextureSizes = new();   // name → largest dimension

        // Rendering / quality
        public int Msaa;                    // QualitySettings.antiAliasing (URP asset value if readable)
        public float RenderScale = 1f;
        public float ShadowDistance;
        public string PipelineName;

        // Where the cost is (grouped by the first two hierarchy levels, e.g. "Generator/Engine"), largest first, top 5.
        public readonly List<KeyValuePair<string, long>> HeaviestGeometry = new();
        public readonly List<KeyValuePair<string, long>> ShadowedLightGroups = new();
        public readonly List<string> MissingMaterialObjects = new();   // up to 5 paths
        public readonly List<string> MissingMeshObjects = new();

        // Scene wiring
        public int ActiveCameras, InteractionManagers, MissingMaterialSlots, MissingMeshes;
        public readonly List<string> MissingReferences = new();   // filled by the Editor (missing scripts / prefab links)

        // Reach
        public bool HasPlayer;
        public Vector3 PlayerPosition;
        public float FloorY;
        public readonly List<EnvironmentTarget> Targets = new();

        /// <summary>Texture names above <paramref name="maxSize"/>, largest first (for the findings' "worst offenders").</summary>
        public List<KeyValuePair<string, int>> OversizeTextures(int maxSize)
        {
            var list = TextureSizes.FindAll(t => t.Value > maxSize);
            list.Sort((a, b) => b.Value.CompareTo(a.Value));
            return list;
        }
    }
}
