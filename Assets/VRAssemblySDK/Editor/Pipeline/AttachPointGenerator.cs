using UnityEngine;
using UnityEditor;

namespace VRAssemblySDK.Editor
{
    /// <summary>
    /// Stage 3 of the setup pipeline (attach points) and Stage 5 (snap points).
    ///
    /// ATTACH POINTS
    ///   A child transform named "AttachPoint" is placed at the geometric centre of
    ///   each part's combined mesh bounds.  It is the grab/snap alignment point for
    ///   every backend (XRI attachTransform; the Meta SnapInteractor sits on it) so
    ///   hands feel like they grip the visual centre of the
    ///   object rather than its transform pivot (which is often at the origin in
    ///   CAD exports).
    ///
    /// SNAP POINTS
    ///   For each detected socket pair one "SnapPoint_NN" child is created on each
    ///   involved part.  The snap point is placed at the world-space contact midpoint
    ///   transformed into the part's local space.
    ///   In Phase 3 these transforms are wired to AssemblySocket._snapTransform so
    ///   the part aligns cleanly when it snaps.
    ///
    /// All created GameObjects are registered with Undo so the entire setup pass
    /// can be undone with Ctrl+Z.
    /// </summary>
    public static class AttachPointGenerator
    {
        private const string AttachPointName = "AttachPoint";
        private const string SnapPointPrefix = "SnapPoint_";

        // ── Public API ────────────────────────────────────────────────────────

        /// <summary>
        /// Ensures every part in the context has an "AttachPoint" child.
        /// Called in Stage 3, before socket detection.
        /// </summary>
        public static void Generate(SetupContext context)
        {
            foreach (var part in context.Parts)
                EnsureAttachPoint(part);

            context.AddLog(
                $"AttachPointGenerator: attach points ensured for {context.Parts.Count} part(s).");
        }

        /// <summary>
        /// Creates "SnapPoint_NN" children on both parts of each detected socket pair.
        /// Called in Stage 5, after socket detection.
        /// </summary>
        public static void GenerateSnapPoints(SetupContext context)
        {
            int count = 0;
            foreach (var pair in context.SocketPairs)
            {
                // Each end of the pair gets its own SnapPoint
                AddSnapPoint(pair.PartA, pair.ContactPoint, count);
                AddSnapPoint(pair.PartB, pair.ContactPoint, count);
                count++;
            }

            context.AddLog(
                $"AttachPointGenerator: generated {count} snap-point pair(s) across " +
                $"{context.SocketPairs.Count} detected socket pair(s).");
        }

        // ── Internal helpers ──────────────────────────────────────────────────

        /// <summary>
        /// Returns the existing AttachPoint transform, or creates a new one.
        /// Position is set to the part's local-bounds centre.
        /// </summary>
        private static Transform EnsureAttachPoint(ParsedPartInfo part)
        {
            Transform existing = part.Root.Find(AttachPointName);
            if (existing != null) return existing;

            var go = new GameObject(AttachPointName);
            Undo.RegisterCreatedObjectUndo(go, $"Create AttachPoint [{part.PartID}]");

            Transform t = go.transform;
            t.SetParent(part.Root, worldPositionStays: false);
            t.SetLocalPositionAndRotation(part.LocalBounds.center, Quaternion.identity);
            t.localScale = Vector3.one;

            return t;
        }

        /// <summary>
        /// Creates a SnapPoint child on <paramref name="part"/> positioned at
        /// <paramref name="worldContactPoint"/> in local space.
        /// Re-uses an existing child with the same name to avoid duplicates on
        /// repeated setup runs.
        /// </summary>
        private static void AddSnapPoint(ParsedPartInfo part, Vector3 worldContactPoint, int index)
        {
            string    childName = $"{SnapPointPrefix}{index:D2}";
            Transform existing  = part.Root.Find(childName);

            if (existing != null)
            {
                // Update position in case the detection result changed
                existing.localPosition = part.Root.InverseTransformPoint(worldContactPoint);
                return;
            }

            var go = new GameObject(childName);
            Undo.RegisterCreatedObjectUndo(go, $"Create SnapPoint [{part.PartID}:{index}]");

            Transform t = go.transform;
            t.SetParent(part.Root, worldPositionStays: false);
            t.localPosition = part.Root.InverseTransformPoint(worldContactPoint);
            t.localRotation = Quaternion.identity;
            t.localScale    = Vector3.one;
        }
    }
}
