using System.Collections.Generic;
using System.Text;
using UnityEngine;
using VRAssemblySDK.Core;

namespace VRAssemblySDK.Editor
{
    /// <summary>
    /// Stage 1 of the setup pipeline.
    ///
    /// Walks the root GameObject's child hierarchy and builds a
    /// <see cref="ParsedPartInfo"/> for every assemblable part found.
    ///
    /// Strategy:
    ///   • Direct children of the root are treated as individual parts.
    ///   • Each child is recursively searched for MeshFilters.
    ///   • Children that contain no geometry are silently skipped
    ///     (they are structural-only transforms common in CAD exports).
    ///   • If the root itself has no children, the root is treated as a
    ///     single-part assembly.
    ///   • Bounds are computed in both local (for collider sizing) and
    ///     world space (for socket detection).
    ///
    /// SkinnedMeshRenderer is intentionally ignored — the SDK targets
    /// rigid industrial assemblies only (per the master spec).
    /// </summary>
    public static class HierarchyParser
    {
        // ── Public API ────────────────────────────────────────────────────────

        /// <summary>
        /// Parses <paramref name="context"/>.RootObject and populates
        /// <paramref name="context"/>.Parts.
        /// </summary>
        public static void Parse(SetupContext context)
        {
            context.Parts.Clear();

            if (context.RootObject == null)
            {
                context.AddError("HierarchyParser: RootObject is null.");
                return;
            }

            Transform root       = context.RootObject.transform;
            int       childCount = root.childCount;

            if (childCount == 0)
            {
                // Root IS the single part (e.g. a single-mesh FBX import)
                var single = BuildPartInfo(root, 0);
                if (single != null) context.Parts.Add(single);
                context.AddLog("HierarchyParser: root has no children — treated as a single part.");
                return;
            }

            int partIndex = 0;
            for (int i = 0; i < childCount; i++)
            {
                Transform child = root.GetChild(i);

                // Skip socket sibling GOs created by a previous wizard run.
                // They share names ending in "_socket" and carry an AssemblySocket
                // component (which extends XRSocketInteractor).  Treating them as
                // parts produces false "missing Rigidbody / physical collider" errors.
                if (IsSocketSibling(child)) continue;

                var info = BuildPartInfo(child, partIndex);

                if (info == null) continue;   // no geometry — skip

                context.Parts.Add(info);
                partIndex++;
            }

            int socketSiblings = 0;
            for (int i = 0; i < childCount; i++)
                if (IsSocketSibling(root.GetChild(i))) socketSiblings++;

            context.AddLog($"HierarchyParser: {context.Parts.Count} part(s) found " +
                           $"under '{root.name}' ({childCount} total children, " +
                           $"{socketSiblings} socket sibling(s) skipped, " +
                           $"{childCount - context.Parts.Count - socketSiblings} skipped — no mesh).");
        }

        // ── Socket sibling detection ──────────────────────────────────────────

        /// <summary>
        /// Returns true when <paramref name="t"/> is a socket GO produced by a
        /// previous wizard run — identified by either:
        ///   a) the presence of an AssemblySocket (any backend) or an XRSocketInteractor, or
        ///   b) the name ending with "_socket" (belt-and-suspenders for prefab variants
        ///      where the component type check may not resolve during a parse-only pass).
        /// These GOs must never be treated as assembly parts.
        /// </summary>
        private static bool IsSocketSibling(Transform t)
        {
            // Component check (reliable when AssemblySocket is already compiled)
            if (t.GetComponent<AssemblySocket>() != null) return true;
            if (t.GetComponent<UnityEngine.XR.Interaction.Toolkit.Interactors.XRSocketInteractor>() != null) return true;

            // Name-suffix fallback (catches the case where components haven't been
            // added yet but ColliderGenerator already created the sibling GO)
            if (t.name.EndsWith("_socket", System.StringComparison.OrdinalIgnoreCase)) return true;

            return false;
        }

        // ── Internal builders ─────────────────────────────────────────────────

        private static ParsedPartInfo BuildPartInfo(Transform partRoot, int fallbackIndex)
        {
            var meshFilters = new List<MeshFilter>();
            CollectMeshFilters(partRoot, meshFilters);

            if (meshFilters.Count == 0) return null;   // geometry-free node

            string partID = SanitiseID(partRoot.name, fallbackIndex);

            Bounds worldBounds = ComputeWorldBounds(meshFilters);
            Bounds localBounds = ComputeTightLocalBounds(meshFilters, partRoot);

            return new ParsedPartInfo
            {
                Root        = partRoot,
                PartID      = partID,
                DisplayName = partRoot.name,
                WorldBounds = worldBounds,
                LocalBounds = localBounds,
                Meshes      = meshFilters
            };
        }

        // ── Mesh collection ───────────────────────────────────────────────────

        /// <summary>
        /// Depth-first traversal collecting every MeshFilter with a valid sharedMesh.
        /// Deliberately skips SkinnedMeshRenderer.
        /// </summary>
        private static void CollectMeshFilters(Transform t, List<MeshFilter> results)
        {
            var mf = t.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null)
                results.Add(mf);

            for (int i = 0; i < t.childCount; i++)
                CollectMeshFilters(t.GetChild(i), results);
        }

        // ── Bounds computation ────────────────────────────────────────────────

        private static Bounds ComputeWorldBounds(List<MeshFilter> filters)
        {
            Bounds result      = default;
            bool   initialised = false;

            foreach (var mf in filters)
            {
                if (mf.sharedMesh == null) continue;

                // Prefer Renderer.bounds (already world-space); fall back to
                // manually transforming mesh.bounds corners if no Renderer.
                Bounds wb;
                var renderer = mf.GetComponent<Renderer>();
                if (renderer != null)
                {
                    wb = renderer.bounds;
                }
                else
                {
                    wb = TransformBoundsToWorld(mf.sharedMesh.bounds, mf.transform);
                }

                if (!initialised) { result = wb; initialised = true; }
                else               result.Encapsulate(wb);
            }

            return result;
        }

        /// <summary>
        /// Transforms eight corners of a local-space <see cref="Bounds"/> to world
        /// space and returns the enclosing world-space bounds.
        /// Used when no Renderer is present (pure-mesh nodes).
        /// </summary>
        private static Bounds TransformBoundsToWorld(Bounds local, Transform t)
        {
            Vector3 c = local.center;
            Vector3 e = local.extents;

            // All 8 corners of the AABB
            Bounds wb = new Bounds(t.TransformPoint(c + new Vector3( e.x,  e.y,  e.z)), Vector3.zero);
            wb.Encapsulate(t.TransformPoint(c + new Vector3(-e.x,  e.y,  e.z)));
            wb.Encapsulate(t.TransformPoint(c + new Vector3( e.x, -e.y,  e.z)));
            wb.Encapsulate(t.TransformPoint(c + new Vector3(-e.x, -e.y,  e.z)));
            wb.Encapsulate(t.TransformPoint(c + new Vector3( e.x,  e.y, -e.z)));
            wb.Encapsulate(t.TransformPoint(c + new Vector3(-e.x,  e.y, -e.z)));
            wb.Encapsulate(t.TransformPoint(c + new Vector3( e.x, -e.y, -e.z)));
            wb.Encapsulate(t.TransformPoint(c + new Vector3(-e.x, -e.y, -e.z)));
            return wb;
        }

        /// <summary>
        /// Computes a TIGHT bounds in <paramref name="root"/>'s local frame by
        /// transforming each mesh's own tight <c>mesh.bounds</c> corners directly
        /// into the root frame — a single AABB fit in the target space.
        ///
        /// Why not convert the world AABB?  Converting mesh → world-AABB →
        /// root-local-AABB performs TWO axis-aligned fits.  Every fit around a
        /// rotated box inflates it (up to √3×), and FBX imports almost always
        /// carry a −90° X root rotation plus per-part child rotations, so the
        /// double fit produced colliders and socket triggers visibly larger than
        /// the model.  Going mesh-local → root-local in one matrix keeps the box
        /// as tight as an axis-aligned box in the root frame can be, and matches
        /// what the physical collider generator expects.
        /// </summary>
        private static Bounds ComputeTightLocalBounds(List<MeshFilter> filters, Transform root)
        {
            Bounds    result      = default;
            bool      initialised = false;
            Matrix4x4 worldToRoot = root.worldToLocalMatrix;

            foreach (var mf in filters)
            {
                if (mf.sharedMesh == null) continue;

                Bounds    mb         = mf.sharedMesh.bounds; // tight, mesh-local
                Matrix4x4 meshToRoot = worldToRoot * mf.transform.localToWorldMatrix;
                Vector3   c          = mb.center;
                Vector3   e          = mb.extents;

                for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    Vector3 corner = meshToRoot.MultiplyPoint3x4(
                        c + new Vector3(sx * e.x, sy * e.y, sz * e.z));

                    if (!initialised)
                    {
                        result      = new Bounds(corner, Vector3.zero);
                        initialised = true;
                    }
                    else
                    {
                        result.Encapsulate(corner);
                    }
                }
            }

            return result;
        }

        // ── ID sanitisation ───────────────────────────────────────────────────

        /// <summary>
        /// Converts an arbitrary GameObject name into a valid, unique-friendly
        /// part identifier (letters, digits, underscores; no leading digit).
        /// E.g. "Bolt M6 (2)" → "Bolt_M6__2_"
        /// </summary>
        private static string SanitiseID(string rawName, int fallbackIndex)
        {
            if (string.IsNullOrWhiteSpace(rawName))
                return $"Part_{fallbackIndex:D3}";

            var sb = new StringBuilder(rawName.Length);
            bool lastWasUnderscore = false;

            foreach (char ch in rawName)
            {
                if (char.IsLetterOrDigit(ch))
                {
                    sb.Append(ch);
                    lastWasUnderscore = false;
                }
                else if (!lastWasUnderscore)
                {
                    sb.Append('_');
                    lastWasUnderscore = true;
                }
            }

            string result = sb.ToString().Trim('_');

            // Guard leading digit (invalid C# identifier start)
            if (result.Length > 0 && char.IsDigit(result[0]))
                result = "Part_" + result;

            return string.IsNullOrEmpty(result) ? $"Part_{fallbackIndex:D3}" : result;
        }
    }
}
