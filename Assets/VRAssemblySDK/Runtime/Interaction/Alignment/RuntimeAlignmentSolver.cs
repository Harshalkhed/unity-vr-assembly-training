using System.Collections.Generic;
using UnityEngine;
using VRAssemblySDK.Core;
using VRAssemblySDK.Interaction.Anchors;

namespace VRAssemblySDK.Interaction.Alignment
{
    /// <summary>
    /// Phase 3A — Runtime Alignment Solver
    ///
    /// Computes how well a grabbed part's SnapAnchor aligns with a socket's
    /// SnapTransform and drives the magnetic snap interpolation.
    ///
    /// Design:
    ///   - Completely stateless for scoring (pure functions).
    ///   - Stateful for magnetic pull (tracks blend progress per active pair).
    ///   - No allocations in hot path: all collections are pre-allocated or
    ///     re-used via the SnapScore struct (value type).
    ///   - Called by AssemblySocket each FixedUpdate when a part is hovering.
    ///
    /// Snap scoring:
    ///   1. Position proximity (0–1, 1 = within snap distance).
    ///   2. Rotational alignment (0–1, 1 = within angle tolerance).
    ///   3. Combined score = posScore * rotScore.
    ///   4. Snap triggers when combined score >= threshold (default 0.7).
    ///
    /// Multi-point alignment:
    ///   For parts with multiple SnapAnchors (e.g., a two-bolt flange),
    ///   all anchors must individually exceed the threshold.
    /// </summary>
    public class RuntimeAlignmentSolver : MonoBehaviour
    {
        // ── Inspector ─────────────────────────────────────────────────────

        [Header("Snap Thresholds")]
        [Tooltip("Minimum combined snap score (0-1) required to trigger a snap.")]
        [Range(0f, 1f)]
        [SerializeField] private float _snapThreshold = 0.7f;

        [Tooltip("Minimum score to begin magnetic interpolation toward the socket.")]
        [Range(0f, 1f)]
        [SerializeField] private float _magneticEntryThreshold = 0.3f;

        [Header("Magnetic Interpolation")]
        [Tooltip("Speed (m/s) at which position is pulled toward the socket during magnetic approach.")]
        [SerializeField] private float _magneticPositionSpeed = 6f;

        [Tooltip("Speed (deg/s) at which rotation is pulled toward socket orientation.")]
        [SerializeField] private float _magneticRotationSpeed = 180f;

        // ── Nested types ──────────────────────────────────────────────────

        /// <summary>Value-type snap score result — zero GC allocations.</summary>
        public struct SnapScore
        {
            public float PositionScore;   // 0-1
            public float RotationScore;   // 0-1
            public float Combined;        // PositionScore * RotationScore

            public bool IsAboveThreshold(float threshold) => Combined >= threshold;
        }

        // ── Singleton-style access (scene-scoped, not global) ─────────────

        private static RuntimeAlignmentSolver _instance;
        public static RuntimeAlignmentSolver Instance => _instance;

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(this);
                return;
            }
            _instance = this;
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        // ── Scoring API (stateless) ───────────────────────────────────────

        /// <summary>
        /// Scores how well <paramref name="part"/> aligns with <paramref name="socket"/>.
        /// Uses the part's SnapAnchor if available, otherwise falls back to part root.
        /// </summary>
        public SnapScore ScoreAlignment(AssemblablePart part, AssemblySocket socket)
        {
            if (part == null || socket == null)
                return default;

            var anchors   = part.GetComponent<PartAnchorSystem>();
            var partPoint = anchors != null ? anchors.SnapAnchor : part.transform;
            var target    = socket.SnapTransform;

            return ScorePoints(partPoint.position, partPoint.rotation,
                               target.position,   target.rotation,
                               socket.SocketData?.snapDistance      ?? 0.05f,
                               socket.SocketData?.snapAngleTolerance ?? 30f);
        }

        /// <summary>
        /// Scores alignment given explicit positions/rotations and tolerances.
        /// Useful for multi-point scoring without component dependencies.
        /// </summary>
        public static SnapScore ScorePoints(
            Vector3    partPos,    Quaternion partRot,
            Vector3    socketPos,  Quaternion socketRot,
            float      snapDist,   float      angleTol)
        {
            // Position score: 1 at zero distance, 0 at snapDist
            float dist   = Vector3.Distance(partPos, socketPos);
            float posSc  = Mathf.Clamp01(1f - dist / Mathf.Max(snapDist, 0.001f));

            // Rotation score: 1 at perfect alignment, 0 at angleTol degrees
            float angle  = Quaternion.Angle(partRot, socketRot);
            float rotSc  = angleTol <= 0f
                ? 1f  // angle tolerance disabled → always pass
                : Mathf.Clamp01(1f - angle / Mathf.Max(angleTol, 0.001f));

            return new SnapScore
            {
                PositionScore = posSc,
                RotationScore = rotSc,
                Combined      = posSc * rotSc
            };
        }

        // ── Magnetic pull API (stateful) ──────────────────────────────────

        /// <summary>
        /// Drives the magnetic approach animation. Call from FixedUpdate
        /// or Update while a part is hovering a socket.
        /// Returns true when the part has been pulled close enough to snap.
        /// </summary>
        public bool ApplyMagneticPull(AssemblablePart part, AssemblySocket socket)
        {
            var score = ScoreAlignment(part, socket);
            if (score.Combined < _magneticEntryThreshold) return false;

            var target    = socket.SnapTransform;
            var anchors   = part.GetComponent<PartAnchorSystem>();
            var partPoint = anchors != null ? anchors.SnapAnchor : part.transform;
            var root      = part.transform;

            // Position offset: move root so that SnapAnchor reaches socket SnapTransform
            var anchorOffset = partPoint.position - root.position;
            var desiredRoot  = target.position - anchorOffset;

            root.position = Vector3.MoveTowards(
                root.position, desiredRoot,
                _magneticPositionSpeed * Time.deltaTime);

            root.rotation = Quaternion.RotateTowards(
                root.rotation, target.rotation,
                _magneticRotationSpeed * Time.deltaTime);

            // Re-score after movement this frame
            var postScore = ScoreAlignment(part, socket);
            return postScore.IsAboveThreshold(_snapThreshold);
        }

        // ── Multi-point alignment ─────────────────────────────────────────

        /// <summary>
        /// Scores multiple anchor-socket pairs simultaneously.
        /// All pairs must exceed the threshold for a snap to be valid.
        /// </summary>
        public bool ScoreMultiPoint(
            IReadOnlyList<(Transform anchor, Transform target, float snapDist, float angleTol)> pairs)
        {
            foreach (var (anchor, target, snapDist, angleTol) in pairs)
            {
                var score = ScorePoints(
                    anchor.position, anchor.rotation,
                    target.position, target.rotation,
                    snapDist, angleTol);

                if (!score.IsAboveThreshold(_snapThreshold))
                    return false;
            }
            return true;
        }

        // ── Public properties for tuning at runtime ───────────────────────

        public float SnapThreshold         => _snapThreshold;
        public float MagneticEntryThreshold => _magneticEntryThreshold;
    }
}
