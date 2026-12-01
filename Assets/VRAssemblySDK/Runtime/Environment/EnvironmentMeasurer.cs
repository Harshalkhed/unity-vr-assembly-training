using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.XR.Interaction.Toolkit;
using VRAssemblySDK.Core;
using VRAssemblySDK.UI.ProcedureBoard;

namespace VRAssemblySDK.Devices
{
    /// <summary>
    /// Measures the loaded scene(s) into an <see cref="EnvironmentMetrics"/>. Scans the whole scene, so call it
    /// on demand (validation, diagnostics) — never from a hot path. Works in the Editor and in Development builds.
    ///
    /// Counts are UPPER BOUNDS of what a frame costs: every enabled renderer and light is counted whether or not the
    /// camera sees it, which is the right side to err on for a budget check done before a headset is ever put on.
    /// </summary>
    public static class EnvironmentMeasurer
    {
        public static EnvironmentMetrics Measure()
        {
            var m = new EnvironmentMetrics();
            MeasureRenderers(m);
            MeasureLights(m);
            MeasurePhysics(m);
            MeasureQuality(m);
            MeasureWiring(m);
            MeasureTargets(m);
            return m;
        }

        // ── Geometry, materials, textures ─────────────────────────────────

        private static void MeasureRenderers(EnvironmentMetrics m)
        {
            var triCache = new Dictionary<Mesh, long>();
            var geometryByGroup = new Dictionary<string, long>();
            var textures = new HashSet<Texture>();
            var materials = new HashSet<Material>();

            foreach (var r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (!r.enabled || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;

                m.Renderers++;
                var mats = r.sharedMaterials;
                m.MaterialSlots += Mathf.Max(1, mats.Length);

                bool missingMat = false;
                foreach (var mat in mats)
                {
                    if (mat == null) { m.MissingMaterialSlots++; missingMat = true; continue; }
                    materials.Add(mat);
                }

                Mesh mesh = null;
                if (r is SkinnedMeshRenderer sk) { m.SkinnedMeshes++; mesh = sk.sharedMesh; }
                else if (r.TryGetComponent(out MeshFilter mf)) mesh = mf.sharedMesh;

                if (missingMat && m.MissingMaterialObjects.Count < 5) m.MissingMaterialObjects.Add(PathOf(r.transform));
                if (r is MeshRenderer && mesh == null) { m.MissingMeshes++; if (m.MissingMeshObjects.Count < 5) m.MissingMeshObjects.Add(PathOf(r.transform)); }
                if (mesh != null)
                {
                    if (!triCache.TryGetValue(mesh, out long tris)) triCache[mesh] = tris = Triangles(mesh);
                    m.Triangles += tris;
                    string g = GroupOf(r.transform);
                    geometryByGroup[g] = (geometryByGroup.TryGetValue(g, out long sofar) ? sofar : 0) + tris;
                }
            }

            Top5(geometryByGroup, m.HeaviestGeometry);

            foreach (var mat in materials)
                foreach (var name in mat.GetTexturePropertyNames())
                {
                    var tex = mat.GetTexture(name);
                    if (tex != null) textures.Add(tex);
                }

            double bytes = 0;
            foreach (var t in textures)
            {
                bytes += EstimateBytes(t);
                m.TextureSizes.Add(new KeyValuePair<string, int>(t.name, Mathf.Max(t.width, t.height)));
            }
            m.TextureMemoryMB = (float)(bytes / (1024.0 * 1024.0));
        }

        // "Root/Child" — the first two hierarchy levels, so a thousand sub-meshes of one machine read as one line.
        private static string GroupOf(Transform t)
        {
            var chain = new List<string>(4);
            for (var c = t; c != null; c = c.parent) chain.Add(c.name);
            chain.Reverse();
            return chain.Count == 1 ? chain[0] : chain[0] + "/" + chain[1];
        }

        private static string PathOf(Transform t)
        {
            var parts = new List<string>(6);
            for (var c = t; c != null && parts.Count < 8; c = c.parent) parts.Add(c.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        private static void Top5(Dictionary<string, long> groups, List<KeyValuePair<string, long>> into)
        {
            into.Clear();
            into.AddRange(groups.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, System.StringComparer.Ordinal).Take(5));
        }

        private static long Triangles(Mesh mesh)
        {
            long n = 0;
            for (int i = 0; i < mesh.subMeshCount; i++)
                if (mesh.GetTopology(i) == MeshTopology.Triangles) n += mesh.GetIndexCount(i) / 3;
            return n;
        }

        // Block-size arithmetic on the format actually in memory (so compressed textures count as compressed), × 4/3
        // for the mip chain. In the Editor this is the editor-platform format; the Quest build may differ.
        private static double EstimateBytes(Texture t)
        {
            try
            {
                var fmt = t.graphicsFormat;
                uint block = GraphicsFormatUtility.GetBlockSize(fmt);
                uint bw = GraphicsFormatUtility.GetBlockWidth(fmt), bh = GraphicsFormatUtility.GetBlockHeight(fmt);
                if (block == 0 || bw == 0 || bh == 0) return 0;

                double blocks = System.Math.Ceiling(t.width / (double)bw) * System.Math.Ceiling(t.height / (double)bh);
                double size = blocks * block;
                bool mips = t is Texture2D t2 ? t2.mipmapCount > 1 : t is RenderTexture rt ? rt.useMipMap : false;
                if (mips) size *= 4.0 / 3.0;
                if (t is Texture3D t3) size *= t3.depth;
                if (t is Cubemap) size *= 6;
                return size;
            }
            catch { return 0; }
        }

        // ── Lights ────────────────────────────────────────────────────────

        private static void MeasureLights(EnvironmentMetrics m)
        {
            var shadowedByGroup = new Dictionary<string, long>();
            foreach (var l in Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (!l.enabled) continue;
                m.TotalLights++;
                if (l.type == LightType.Directional) continue;                       // the main light is budgeted by shadow distance
                if (l.bakingOutput.lightmapBakeType == LightmapBakeType.Baked) continue;   // costs nothing at runtime

                m.RealtimeAdditionalLights++;
                if (l.shadows != LightShadows.None)
                {
                    m.ShadowedAdditionalLights++;
                    string g = GroupOf(l.transform);
                    shadowedByGroup[g] = (shadowedByGroup.TryGetValue(g, out long n) ? n : 0) + 1;
                }
            }

            Top5(shadowedByGroup, m.ShadowedLightGroups);

            foreach (var p in Object.FindObjectsByType<ReflectionProbe>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (p.enabled && p.mode == UnityEngine.Rendering.ReflectionProbeMode.Realtime) m.RealtimeReflectionProbes++;
        }

        // ── Physics ───────────────────────────────────────────────────────

        private static void MeasurePhysics(EnvironmentMetrics m)
        {
            foreach (var rb in Object.FindObjectsByType<Rigidbody>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (!rb.isKinematic) m.DynamicRigidbodies++;

            foreach (var mc in Object.FindObjectsByType<MeshCollider>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (mc.enabled && !mc.convex) m.NonConvexMeshColliders++;
        }

        // ── Quality / pipeline ────────────────────────────────────────────

        private static void MeasureQuality(EnvironmentMetrics m)
        {
            var pipeline = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;
            m.PipelineName = pipeline != null ? pipeline.name : "built-in";
            m.Msaa = Mathf.Max(1, QualitySettings.antiAliasing);
            m.ShadowDistance = QualitySettings.shadowDistance;

            // URP-specific values by reflection, so the SDK takes no hard dependency on the URP package.
            if (pipeline != null)
            {
                if (Read<int>(pipeline, "msaaSampleCount", out int msaa)) m.Msaa = Mathf.Max(1, msaa);
                if (Read<float>(pipeline, "renderScale", out float scale)) m.RenderScale = scale;
                if (Read<float>(pipeline, "shadowDistance", out float dist)) m.ShadowDistance = dist;
            }
        }

        private static bool Read<T>(object target, string property, out T value)
        {
            value = default;
            try
            {
                var p = target.GetType().GetProperty(property);
                if (p == null || !(p.GetValue(target) is T v)) return false;
                value = v; return true;
            }
            catch { return false; }
        }

        // ── Scene wiring ──────────────────────────────────────────────────

        private static void MeasureWiring(EnvironmentMetrics m)
        {
            m.ActiveCameras = Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                .Count(c => c.enabled && c.targetTexture == null);
            m.InteractionManagers = Object.FindObjectsByType<XRInteractionManager>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).Length;
        }

        // ── Reach ─────────────────────────────────────────────────────────

        private static void MeasureTargets(EnvironmentMetrics m)
        {
            var cam = Camera.main ?? Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).FirstOrDefault(c => c.enabled);
            if (cam != null)
            {
                m.HasPlayer = true;
                m.PlayerPosition = cam.transform.position;
                // Under an XR rig the root is the floor; otherwise estimate the floor from a standing eye height.
                m.FloorY = cam.transform.root != cam.transform ? cam.transform.root.position.y : cam.transform.position.y - 1.6f;
            }

            var installPos = new Dictionary<string, Vector3>();
            foreach (var s in Object.FindObjectsByType<AssemblySocket>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                var pos = s.SnapTransform != null ? s.SnapTransform.position : s.transform.position;
                if (!s.IsStaging && !string.IsNullOrEmpty(s.AcceptsPartID)) installPos[s.AcceptsPartID] = pos;
                m.Targets.Add(new EnvironmentTarget { Name = s.SocketID, Kind = s.IsStaging ? TargetKind.TraySlot : TargetKind.InstallSocket, Position = pos });
            }

            foreach (var t in m.Targets.Where(t => t.Kind == TargetKind.TraySlot))
            {
                var socket = Object.FindObjectsByType<AssemblySocket>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).FirstOrDefault(s => s.SocketID == t.Name);
                string partID = socket != null ? socket.AcceptsPartID : null;
                if (partID != null && installPos.TryGetValue(partID, out var ip)) { t.HasPair = true; t.PairedPosition = ip; t.PairedWith = partID; }
            }

            foreach (var board in Object.FindObjectsByType<ProcedureBoardController>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                m.Targets.Add(new EnvironmentTarget { Name = board.name, Kind = TargetKind.Board, Position = board.transform.position });
        }
    }
}
