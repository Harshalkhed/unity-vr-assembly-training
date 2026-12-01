using System.Collections.Generic;
using UnityEngine;
using UnityEditor;

namespace VRAssemblySDK.Editor
{
    /// <summary>
    /// Stage 4 of the setup pipeline.
    ///
    /// Detects which pairs of parts are physically adjacent and should share a
    /// socket relationship in the final assembly.
    ///
    /// ── METHOD A: Bounds Overlap ──────────────────────────────────────────────
    ///   Each part's world-space AABB is expanded by <c>SocketProximityThreshold</c>
    ///   and tested pairwise for intersection.  Fast O(n²) pass, works on any
    ///   hierarchy before colliders exist.  Confidence: 0.80.
    ///
    ///   Best for:
    ///     - Quick analysis runs ("Analyze Only")
    ///     - Assemblies with clearly separated parts (no mesh overlap)
    ///
    /// ── METHOD B: Expanded Collider (Physics Query) ───────────────────────────
    ///   For each part a slightly expanded BoxCollider query (Physics.OverlapBox)
    ///   finds neighbors at physics-engine precision.  Requires that ColliderGenerator
    ///   has already run.  Confidence: 0.90.
    ///
    ///   Best for:
    ///     - Complex non-box shapes where bounds overlap would give false positives
    ///     - Large assemblies where bounds are naturally close everywhere
    ///
    /// ── BOTH ─────────────────────────────────────────────────────────────────
    ///   Runs Method A first, then Method B; merges without duplicates.  Gives the
    ///   highest recall at the cost of some extra physics work.  Recommended default.
    ///
    /// All detected pairs are stored in <see cref="SetupContext.SocketPairs"/> for
    /// consumption by AttachPointGenerator and AssemblyDefinitionBuilder.
    /// </summary>
    public static class SocketDetectionSystem
    {
        // ── Public API ────────────────────────────────────────────────────────

        public static void Detect(SetupContext context)
        {
            context.SocketPairs.Clear();

            switch (context.Settings.DetectionMethod)
            {
                case SocketDetectionMethod.BoundsOverlap:
                    RunMethodA(context);
                    break;

                case SocketDetectionMethod.ExpandedCollider:
                    RunMethodB(context);
                    break;

                case SocketDetectionMethod.Both:
                default:
                    RunMethodA(context);
                    RunMethodB(context);   // RunMethodB de-duplicates internally
                    break;
            }

            context.AddLog(
                $"SocketDetectionSystem: detected {context.SocketPairs.Count} socket pair(s) " +
                $"using method [{context.Settings.DetectionMethod}].");
        }

        // ── Method A: Bounds Overlap ──────────────────────────────────────────

        private static void RunMethodA(SetupContext context)
        {
            float       threshold = context.Settings.SocketProximityThreshold;
            var         parts     = context.Parts;

            for (int i = 0; i < parts.Count; i++)
            {
                Bounds expandedA = ExpandBounds(parts[i].WorldBounds, threshold);

                for (int j = i + 1; j < parts.Count; j++)
                {
                    Bounds expandedB = ExpandBounds(parts[j].WorldBounds, threshold);

                    if (!expandedA.Intersects(expandedB)) continue;

                    if (PairAlreadyExists(context.SocketPairs, parts[i], parts[j])) continue;

                    context.SocketPairs.Add(new DetectedSocketPair
                    {
                        PartA        = parts[i],
                        PartB        = parts[j],
                        ContactPoint = ContactMidpoint(parts[i].WorldBounds, parts[j].WorldBounds),
                        Confidence   = 0.80f
                    });
                }
            }
        }

        // ── Method B: Expanded Collider / Physics Query ───────────────────────

        private static void RunMethodB(SetupContext context)
        {
            float threshold = context.Settings.SocketProximityThreshold;
            var   parts     = context.Parts;

            // Build Collider → ParsedPartInfo reverse map for O(1) lookup after hits
            var colliderOwner = new Dictionary<Collider, ParsedPartInfo>();
            foreach (var part in parts)
            {
                // Only index non-trigger colliders on the part root
                foreach (var col in part.Root.GetComponents<Collider>())
                {
                    if (!col.isTrigger)
                        colliderOwner[col] = part;
                }
            }

            if (colliderOwner.Count == 0)
            {
                context.AddLog(
                    "SocketDetectionSystem: Method B skipped — no non-trigger colliders " +
                    "found.  Run ColliderGenerator first, or use BoundsOverlap.");
                return;
            }

            // Sync transforms so Physics queries reflect current scene state
            UnityEngine.Physics.SyncTransforms();

            foreach (var part in parts)
            {
                Bounds  query  = ExpandBounds(part.WorldBounds, threshold);
                Vector3 half   = query.extents;
                Vector3 center = query.center;

                // OverlapBox returns ALL colliders whose bounds overlap the box;
                // we filter to only the colliders we indexed.
                Collider[] hits = UnityEngine.Physics.OverlapBox(
                    center,
                    half,
                    Quaternion.identity,       // world-axis aligned
                    UnityEngine.Physics.AllLayers,
                    QueryTriggerInteraction.Ignore);

                foreach (var hit in hits)
                {
                    if (!colliderOwner.TryGetValue(hit, out var neighbor)) continue;
                    if (neighbor == part) continue;   // same part
                    if (PairAlreadyExists(context.SocketPairs, part, neighbor)) continue;

                    context.SocketPairs.Add(new DetectedSocketPair
                    {
                        PartA        = part,
                        PartB        = neighbor,
                        ContactPoint = ContactMidpoint(part.WorldBounds, neighbor.WorldBounds),
                        Confidence   = 0.90f
                    });
                }
            }
        }

        // ── Utilities ─────────────────────────────────────────────────────────

        /// <summary>
        /// Returns a copy of <paramref name="b"/> expanded by <paramref name="amount"/>
        /// on every side (total growth = 2 × amount per axis).
        /// </summary>
        private static Bounds ExpandBounds(Bounds b, float amount)
        {
            Bounds result = b;
            result.Expand(amount * 2f);
            return result;
        }

        /// <summary>
        /// Returns the midpoint between the closest surface points of two bounds.
        /// This gives a more accurate contact position than a simple centre average.
        /// </summary>
        private static Vector3 ContactMidpoint(Bounds a, Bounds b)
        {
            Vector3 closestOnA = a.ClosestPoint(b.center);
            Vector3 closestOnB = b.ClosestPoint(a.center);
            return (closestOnA + closestOnB) * 0.5f;
        }

        private static bool PairAlreadyExists(
            List<DetectedSocketPair> pairs, ParsedPartInfo a, ParsedPartInfo b)
        {
            foreach (var p in pairs)
            {
                if ((p.PartA == a && p.PartB == b) ||
                    (p.PartA == b && p.PartB == a))
                    return true;
            }
            return false;
        }
    }
}
