using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using VRAssemblySDK.Core;
using VRAssemblySDK.Interfaces;

namespace VRAssemblySDK.Readiness
{
    /// <summary>
    /// Asset readiness analysis (PRD 6.2): is a 3D asset fit to become interactive training content on the target
    /// device? Checks units, scale, pivots, geometry/texture budgets, materials, colliders, naming, hierarchy and
    /// SDK wiring, and returns a verdict with a stable code and a repair hint per finding.
    ///
    /// Complements the setup wizard's own validation (IDs, colliders, components, sockets) rather than replacing it.
    /// Pure runtime-safe code (no UnityEditor); never throws on partial data — imported content is often incomplete.
    /// Thresholds come from <see cref="AssetReadinessSettings"/> (defaults documented there).
    /// </summary>
    public static class AssetReadinessAnalyzer
    {
        private static readonly Regex CopySuffix = new Regex(@"\s\(\d+\)$");
        private const string ErrorShader = "Hidden/InternalErrorShader";

        // ── Entry points ──────────────────────────────────────────────────

        /// <summary>Analyses every AssemblablePart in the loaded scenes (the assembly as it will run).</summary>
        public static ReadinessReport AnalyzeScene(AssetReadinessSettings settings = null)
        {
            var parts = Object.FindObjectsByType<AssemblablePart>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            var roots = parts.Select(p => p.gameObject).OrderBy(g => g.name, System.StringComparer.Ordinal).ToList();

            var report = Analyze(roots, settings, InstallTargets());
            if (roots.Count == 0)
                report.SetFindings.Add(Finding("AR-SET-EMPTY", ValidationSeverity.Warning, "No AssemblablePart found in the loaded scenes — nothing was analysed.",
                    "Run the Assembly Setup Wizard on the model, or analyse a specific object with Analyze(root).", null));
            return report;
        }

        /// <summary>Analyses the part roots found under <paramref name="root"/> (parts, else renderer-bearing children, else the root itself).</summary>
        public static ReadinessReport AnalyzeRoot(GameObject root, AssetReadinessSettings settings = null)
        {
            var roots = CollectAssetRoots(root);
            return Analyze(roots, settings, InstallTargets());
        }

        public static ReadinessReport Analyze(IEnumerable<GameObject> roots, AssetReadinessSettings settings = null,
                                              HashSet<string> installTargets = null)
        {
            var s = AssetReadinessSettings.Resolve(settings);
            var report = new ReadinessReport();

            var list = roots.Where(r => r != null).ToList();
            foreach (var go in list)
            {
                var a = AnalyzeAsset(go, s, installTargets);
                report.Assets.Add(a);
                report.TotalTriangles += a.Metrics.Triangles;
            }

            // Set-level budgets
            if (report.TotalTriangles > s.trianglesTotalError)
                report.SetFindings.Add(Finding("AR-BUDGET-TRIS", ValidationSeverity.Error,
                    $"Total {VRAssemblySDK.Core.NumberFormat.N0(report.TotalTriangles)} triangles exceeds the {VRAssemblySDK.Core.NumberFormat.N0(s.trianglesTotalError)} limit for this device class.",
                    "Decimate or remove detail the learner cannot see; use LODs; merge or hide internal geometry.", null));
            else if (report.TotalTriangles > s.trianglesTotalWarn)
                report.SetFindings.Add(Finding("AR-BUDGET-TRIS", ValidationSeverity.Warning,
                    $"Total {VRAssemblySDK.Core.NumberFormat.N0(report.TotalTriangles)} triangles is above the {VRAssemblySDK.Core.NumberFormat.N0(s.trianglesTotalWarn)} comfortable budget.",
                    "Check the heaviest parts below; decimate or add LODs.", null));

            if (list.Count > s.partCountInfo)
                report.SetFindings.Add(Finding("AR-SET-PARTCOUNT", ValidationSeverity.Info,
                    $"{list.Count} parts — supported, but keep interaction work per part O(1) and profile on device.", null, null));

            return report;
        }

        /// <summary>Which part IDs have an install socket in the scene (used for the "no socket" check).</summary>
        public static HashSet<string> InstallTargets()
        {
            var ids = new HashSet<string>();
            foreach (var socket in Object.FindObjectsByType<AssemblySocket>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (!socket.IsStaging && !string.IsNullOrEmpty(socket.AcceptsPartID)) ids.Add(socket.AcceptsPartID);
            return ids;
        }

        public static List<GameObject> CollectAssetRoots(GameObject root)
        {
            var result = new List<GameObject>();
            if (root == null) return result;

            var parts = root.GetComponentsInChildren<AssemblablePart>(true);
            if (parts.Length > 0) return parts.Select(p => p.gameObject).Distinct().ToList();

            foreach (Transform child in root.transform)
                if (child.GetComponentInChildren<Renderer>(true) != null) result.Add(child.gameObject);

            if (result.Count == 0) result.Add(root);
            return result;
        }

        // ── One asset ─────────────────────────────────────────────────────

        public static AssetReadiness AnalyzeAsset(GameObject go, AssetReadinessSettings settings = null, HashSet<string> installTargets = null)
        {
            var s = AssetReadinessSettings.Resolve(settings);
            var a = new AssetReadiness { Name = go.name, Path = PathOf(go.transform), Object = go };
            void Add(string code, ValidationSeverity sev, string msg, string fix) =>
                a.Findings.Add(Finding(code, sev, msg, fix, go));

            var renderers = go.GetComponentsInChildren<Renderer>(true);
            a.Metrics.Renderers = renderers.Length;

            // Geometry presence ------------------------------------------------
            if (renderers.Length == 0)
            {
                Add("AR-GEO-NONE", ValidationSeverity.Error, "No renderer under this object — there is nothing to see or interact with.",
                    "Check the import (FBX) and that the mesh is assigned; remove the object if it is only an empty group.");
                return a;
            }

            foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
                if (mf.sharedMesh == null)
                    Add("AR-GEO-MESH-MISSING", ValidationSeverity.Error, $"MeshFilter on '{mf.name}' has no mesh.", "Reassign the mesh or re-import the model.");

            // Size / units --------------------------------------------------------
            Bounds bounds = renderers[0].bounds;
            foreach (var r in renderers) bounds.Encapsulate(r.bounds);
            a.Metrics.Size = bounds.size;
            float maxDim = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));

            if (maxDim <= 1e-6f)
                Add("AR-GEO-ZERO", ValidationSeverity.Error, "The asset has zero size.", "Check the mesh and scale; a zero-scaled or empty mesh cannot be grabbed or snapped.");
            else if (maxDim < s.minPartSize)
                Add("AR-UNIT-SMALL", ValidationSeverity.Warning, $"Largest dimension is {maxDim * 1000f:0.#} mm — possibly a unit mismatch (mm imported as m?).",
                    "Check the FBX import Scale Factor / Convert Units; confirm the real-world size.");
            else if (maxDim > s.maxPartSize)
                Add("AR-UNIT-LARGE", ValidationSeverity.Warning, $"Largest dimension is {maxDim:0.##} m — possibly a unit mismatch (cm/mm imported as m?).",
                    "Check the FBX import Scale Factor / Convert Units; confirm the real-world size.");

            // Scale ------------------------------------------------------------------
            CheckScale(go, s, Add);

            // Pivot ------------------------------------------------------------------
            if (maxDim > 1e-6f)
            {
                a.Metrics.PivotOffsetRatio = Vector3.Distance(go.transform.position, bounds.center) / maxDim;
                if (a.Metrics.PivotOffsetRatio > s.pivotWarnRatio)
                    Add("AR-PIVOT-FAR", ValidationSeverity.Warning, $"Pivot is {a.Metrics.PivotOffsetRatio:0.#}× the part size away from its geometry.",
                        "Re-pivot the part at its attach point/centre in the DCC tool or on import; snapping and the tray use the bounds centre, but a wildly distant pivot makes rotation and ghosts unpredictable.");
                else if (a.Metrics.PivotOffsetRatio > s.pivotInfoRatio)
                    Add("AR-PIVOT-OFFSET", ValidationSeverity.Info, $"Pivot is {a.Metrics.PivotOffsetRatio:0.#}× the part size from its geometry (typical for CAD exports).",
                        "No action needed: the wizard's AttachPoint compensates. Re-pivot only if rotation about the pivot looks wrong.");
            }

            // Geometry budget ----------------------------------------------------------
            a.Metrics.Triangles = CountTriangles(go);
            if (a.Metrics.Triangles > s.trianglesPerPartError)
                Add("AR-BUDGET-PART-TRIS", ValidationSeverity.Error, $"{VRAssemblySDK.Core.NumberFormat.N0(a.Metrics.Triangles)} triangles in one part (limit {VRAssemblySDK.Core.NumberFormat.N0(s.trianglesPerPartError)}).",
                    "Decimate in the DCC tool or on import (mesh simplification); remove hidden internal geometry.");
            else if (a.Metrics.Triangles > s.trianglesPerPartWarn)
                Add("AR-BUDGET-PART-TRIS", ValidationSeverity.Warning, $"{VRAssemblySDK.Core.NumberFormat.N0(a.Metrics.Triangles)} triangles in one part (comfortable up to {VRAssemblySDK.Core.NumberFormat.N0(s.trianglesPerPartWarn)}).",
                    "Consider decimation or LODs, especially for parts that repeat.");

            // Materials & textures -------------------------------------------------------
            CheckMaterials(renderers, s, a, Add);

            // Colliders & physics -----------------------------------------------------------
            var colliders = go.GetComponentsInChildren<Collider>(true);
            a.Metrics.Colliders = colliders.Length;
            var rb = go.GetComponent<Rigidbody>();

            if (colliders.Length == 0)
                Add("AR-COL-NONE", ValidationSeverity.Warning, "No collider — the part cannot be grabbed, hovered or snapped.",
                    "Run the Assembly Setup Wizard (it generates colliders), or add a Box/Capsule/convex Mesh collider.");
            if (colliders.Length > s.maxCollidersPerPart)
                Add("AR-COL-MANY", ValidationSeverity.Warning, $"{colliders.Length} colliders on one part (comfortable up to {s.maxCollidersPerPart}).",
                    "Merge colliders into a few primitives; many colliders cost physics time per part.");
            foreach (var mc in colliders.OfType<MeshCollider>())
                if (!mc.convex && rb != null && !rb.isKinematic)
                    Add("AR-COL-NONCONVEX", ValidationSeverity.Error, $"Non-convex MeshCollider on '{mc.name}' with a dynamic Rigidbody — Unity does not support this.",
                        "Tick Convex on the MeshCollider, or replace it with primitive colliders.");

            // SDK wiring -------------------------------------------------------------------------
            var part = go.GetComponent<AssemblablePart>();
            if (part != null)
            {
                if (rb == null)
                    Add("AR-SDK-NORB", ValidationSeverity.Error, "AssemblablePart without a Rigidbody.", "Add a Rigidbody (the wizard does this).");
                if (part.PartData == null)
                    Add("AR-SDK-NODATA", ValidationSeverity.Warning, "No AssemblyPartData assigned — the part ID falls back to the object name.",
                        "Assign the part data asset (the wizard creates one per part).");
                // Any interaction backend counts (Meta ISDK hands, desktop, …). XRI is still recognised by its
                // XRGrabInteractable because XRIPartBackend is only auto-added at runtime, never at authoring time.
                if (go.GetComponent<Interaction.Backend.IPartInteractor>() == null && go.GetComponent<XRGrabInteractable>() == null)
                    Add("AR-SDK-NOGRAB", ValidationSeverity.Warning, "No interaction backend — the part cannot be picked up.",
                        "Add ISDKPartBackend (Meta hands) or an XRGrabInteractable (XRI); the wizard does this.");
                if (installTargets != null && !installTargets.Contains(part.PartID))
                    Add("AR-SDK-NOSOCKET", ValidationSeverity.Warning, $"No install socket accepts part ID '{part.PartID}'.",
                        "Add an AssemblySocket whose Accepts Part ID matches, or confirm this part is never installed.");
            }

            // Naming & hierarchy -------------------------------------------------------------------------
            CheckNaming(go, Add);
            a.Metrics.HierarchyDepth = Depth(go.transform) + DeepestBelow(go.transform);
            if (a.Metrics.HierarchyDepth > s.maxHierarchyDepth)
                Add("AR-HIER-DEEP", ValidationSeverity.Warning, $"Hierarchy depth {a.Metrics.HierarchyDepth} (comfortable up to {s.maxHierarchyDepth}).",
                    "Flatten group nodes left over from the CAD export; deep hierarchies cost transform updates.");

            return a;
        }

        // ── Checks ───────────────────────────────────────────────────────

        private delegate void AddFn(string code, ValidationSeverity sev, string msg, string fix);

        private static void CheckScale(GameObject go, AssetReadinessSettings s, AddFn add)
        {
            bool negative = false, nonUniform = false;
            string nonUniformAt = null;
            int guard = 0;
            for (var t = go.transform; t != null && guard++ < 24; t = t.parent)
            {
                var l = t.localScale;
                if (l.x < 0f || l.y < 0f || l.z < 0f) negative = true;
                float min = Mathf.Min(Mathf.Abs(l.x), Mathf.Min(Mathf.Abs(l.y), Mathf.Abs(l.z)));
                float max = Mathf.Max(Mathf.Abs(l.x), Mathf.Max(Mathf.Abs(l.y), Mathf.Abs(l.z)));
                if (min > 1e-9f && max / min > s.nonUniformTolerance && !nonUniform) { nonUniform = true; nonUniformAt = t.name; }
            }

            if (negative)
                add("AR-SCALE-NEGATIVE", ValidationSeverity.Error, "A negative scale on this object or an ancestor mirrors the mesh (inverted normals, unreliable physics).",
                    "Apply/freeze the transform in the DCC tool, or re-import with the mirror baked into the mesh.");
            if (nonUniform)
                add("AR-SCALE-NONUNIFORM", ValidationSeverity.Warning, $"Non-uniform scale on '{nonUniformAt}' (or an ancestor) — sockets and snapped parts under it get skewed.",
                    "Freeze/apply scale in the DCC tool, or fix the import Scale Factor; never fix a CAD scale with a stretched parent.");

            var w = go.transform.lossyScale;
            bool unit = Mathf.Abs(w.x - 1f) <= s.unitScaleTolerance && Mathf.Abs(w.y - 1f) <= s.unitScaleTolerance && Mathf.Abs(w.z - 1f) <= s.unitScaleTolerance;
            if (!unit && !nonUniform && !negative)
                add("AR-SCALE-NONUNIT", ValidationSeverity.Info, $"World scale is ({w.x:0.###}, {w.y:0.###}, {w.z:0.###}), not 1.",
                    "Fine if intentional (e.g. a scaled CAD root); prefer fixing the import Scale Factor so scale is 1 and physics works in real units.");
        }

        private static void CheckMaterials(Renderer[] renderers, AssetReadinessSettings s, AssetReadiness a, AddFn add)
        {
            var distinct = new HashSet<Material>();
            bool missingReported = false, shaderReported = false;
            int maxTex = 0;

            foreach (var r in renderers)
            {
                foreach (var m in r.sharedMaterials)
                {
                    if (m == null)
                    {
                        if (!missingReported)
                        {
                            missingReported = true;
                            add("AR-MAT-MISSING", ValidationSeverity.Error, $"'{r.name}' has an empty material slot (renders magenta/invisible).",
                                "Assign a material, or reduce the mesh's material slots to match its submeshes.");
                        }
                        continue;
                    }
                    if (!distinct.Add(m)) continue;

                    if (!shaderReported && (m.shader == null || m.shader.name == ErrorShader))
                    {
                        shaderReported = true;
                        add("AR-MAT-SHADER", ValidationSeverity.Error, $"Material '{m.name}' uses a missing/error shader (renders magenta).",
                            "Reassign a supported shader (URP/Lit); if this came from an import, run Edit > Rendering > Materials > Convert to URP.");
                    }
                    else if (!shaderReported && m.shader != null && !m.shader.isSupported)
                    {
                        shaderReported = true;
                        add("AR-MAT-SHADER", ValidationSeverity.Warning, $"Shader '{m.shader.name}' on '{m.name}' is not supported on this platform.", "Use a URP shader for Quest builds.");
                    }

                    foreach (var name in m.GetTexturePropertyNames().Take(8))
                    {
                        var tex = m.GetTexture(name);
                        if (tex != null) maxTex = Mathf.Max(maxTex, Mathf.Max(tex.width, tex.height));
                    }
                }
            }

            a.Metrics.Materials = distinct.Count;
            a.Metrics.MaxTextureSize = maxTex;

            if (distinct.Count > s.maxMaterialsPerPart)
                add("AR-MAT-COUNT", ValidationSeverity.Warning, $"{distinct.Count} materials on one part (comfortable up to {s.maxMaterialsPerPart}).",
                    "Merge materials / atlas textures; each material is extra draw calls.");
            if (maxTex > s.textureSizeError)
                add("AR-TEX-SIZE", ValidationSeverity.Error, $"A texture is {maxTex}px (limit {s.textureSizeError}px).", "Downscale the texture or lower its import Max Size.");
            else if (maxTex > s.textureSizeWarn)
                add("AR-TEX-SIZE", ValidationSeverity.Warning, $"A texture is {maxTex}px (comfortable up to {s.textureSizeWarn}px).", "Lower its import Max Size unless it fills the learner's view.");
        }

        private static void CheckNaming(GameObject go, AddFn add)
        {
            if (CopySuffix.IsMatch(go.name))
                add("AR-NAME-COPY", ValidationSeverity.Warning, $"Name '{go.name}' ends with a duplicate-copy suffix — usually a duplicated object, not a real part.",
                    "Rename it to what it is, or delete it if it is an accidental duplicate.");
            else if (go.name.Any(char.IsWhiteSpace))
                add("AR-NAME-SPACE", ValidationSeverity.Info, $"Name '{go.name}' contains spaces.", "Fine in Unity, but part IDs derived from it become underscore-separated; prefer clean names in the source asset.");

            var parent = go.transform.parent;
            if (parent != null)
            {
                int same = 0;
                foreach (Transform sib in parent) if (sib.name == go.name) same++;
                if (same > 1)
                    add("AR-NAME-DUP", ValidationSeverity.Warning, $"{same} siblings are named '{go.name}'.", "Give each part a unique name; duplicate names make part IDs and logs ambiguous.");
            }
        }

        // ── Helpers ───────────────────────────────────────────────────────

        private static int CountTriangles(GameObject go)
        {
            long total = 0;
            foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true)) total += Triangles(mf.sharedMesh);
            foreach (var sk in go.GetComponentsInChildren<SkinnedMeshRenderer>(true)) total += Triangles(sk.sharedMesh);
            return (int)System.Math.Min(total, int.MaxValue);
        }

        private static long Triangles(Mesh mesh)
        {
            if (mesh == null) return 0;
            long n = 0;
            for (int i = 0; i < mesh.subMeshCount; i++)
                if (mesh.GetTopology(i) == MeshTopology.Triangles) n += mesh.GetIndexCount(i) / 3;
            return n;
        }

        private static int Depth(Transform t) { int d = 0; for (var p = t.parent; p != null && d < 64; p = p.parent) d++; return d; }

        private static int DeepestBelow(Transform t)
        {
            int best = 0;
            foreach (Transform c in t) best = Mathf.Max(best, 1 + DeepestBelow(c));
            return best;
        }

        private static string PathOf(Transform t)
        {
            var parts = new List<string>(6);
            for (var c = t; c != null && parts.Count < 8; c = c.parent) parts.Add(c.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        private static ReadinessFinding Finding(string code, ValidationSeverity sev, string msg, string fix, GameObject target) =>
            new ReadinessFinding { Code = code, Severity = sev, Message = msg, Repair = fix, Target = target, Path = target != null ? PathOf(target.transform) : null };
    }
}
