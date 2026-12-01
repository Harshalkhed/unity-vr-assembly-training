using UnityEngine;

namespace VRAssemblySDK.Interaction.Anchors
{
    /// <summary>
    /// Phase 3A — Interaction Anchor System
    ///
    /// Provides SDK-managed anchor transforms for each assemblable part, completely
    /// decoupled from imported FBX pivots (which are unreliable in industrial CAD exports).
    ///
    /// Anchor hierarchy per part:
    ///   PartRoot
    ///     ├── VisualMesh   — The renderable geometry (follows FBX hierarchy)
    ///     ├── GrabAnchor   — Where the controller "holds" the part
    ///     ├── SnapAnchor   — Alignment reference used by RuntimeAlignmentSolver
    ///     ├── InteractionPivot — Rotation/hinge axis centre
    ///     ├── PhysicsRoot  — Rigidbody centre-of-mass override target
    ///     └── SocketReference — World reference for outward socket detection
    ///
    /// The Editor Setup tool (Phase 2) generates these as child GameObjects.
    /// At runtime this component caches and exposes them with zero GC allocations
    /// after Awake().
    /// </summary>
    public class PartAnchorSystem : MonoBehaviour
    {
        // ── Inspector ─────────────────────────────────────────────────────

        [Header("Anchors (auto-populated by Editor Setup tool)")]
        [SerializeField] private Transform _visualMeshRoot;
        [SerializeField] private Transform _grabAnchor;
        [SerializeField] private Transform _snapAnchor;
        [SerializeField] private Transform _interactionPivot;
        [SerializeField] private Transform _physicsRoot;
        [SerializeField] private Transform _socketReference;

        [Header("Auto-create missing anchors at runtime")]
        [Tooltip("When true, any null anchor above is created as a child transform at Awake." +
                 " Disable if you want strict validation instead.")]
        [SerializeField] private bool _autoCreateMissing = true;

        // ── Public API ────────────────────────────────────────────────────

        /// <summary>Root of the visible mesh hierarchy (may be a multi-level FBX subtree).</summary>
        public Transform VisualMeshRoot     => _visualMeshRoot;

        /// <summary>Point in world space where the grabbing hand or controller attaches.</summary>
        public Transform GrabAnchor         => _grabAnchor;

        /// <summary>Reference transform used for alignment scoring against a socket's SnapTransform.</summary>
        public Transform SnapAnchor         => _snapAnchor;

        /// <summary>Pivot around which constrained rotations (hinge, screw) are applied.</summary>
        public Transform InteractionPivot   => _interactionPivot;

        /// <summary>Centre-of-mass target; the Rigidbody's CoM is set to this position at startup.</summary>
        public Transform PhysicsRoot        => _physicsRoot;

        /// <summary>World reference used by the socket detection system.</summary>
        public Transform SocketReference    => _socketReference;

        // ── Lifecycle ─────────────────────────────────────────────────────

        private void Awake()
        {
            if (_autoCreateMissing)
                EnsureAnchors();

            ApplyCentreOfMass();
        }

        // ── Helpers ───────────────────────────────────────────────────────

        private void EnsureAnchors()
        {
            _visualMeshRoot   = GetOrCreate(_visualMeshRoot,   "VisualMesh");
            _grabAnchor       = GetOrCreate(_grabAnchor,       "GrabAnchor");
            _snapAnchor       = GetOrCreate(_snapAnchor,       "SnapAnchor");
            _interactionPivot = GetOrCreate(_interactionPivot, "InteractionPivot");
            _physicsRoot      = GetOrCreate(_physicsRoot,      "PhysicsRoot");
            _socketReference  = GetOrCreate(_socketReference,  "SocketReference");
        }

        private Transform GetOrCreate(Transform existing, string childName)
        {
            if (existing != null) return existing;

            var found = transform.Find(childName);
            if (found != null) return found;

            var go = new GameObject(childName);
            go.transform.SetParent(transform, worldPositionStays: false);
            return go.transform;
        }

        /// <summary>
        /// Overrides the Rigidbody centre-of-mass to PhysicsRoot's local position.
        /// This stabilises grab behaviour for asymmetric industrial parts.
        /// </summary>
        private void ApplyCentreOfMass()
        {
            if (_physicsRoot == null) return;
            var rb = GetComponent<Rigidbody>();
            if (rb != null)
                rb.centerOfMass = transform.InverseTransformPoint(_physicsRoot.position);
        }

        /// <summary>
        /// Returns the grab attach point to feed the interaction backend's attach transform (XRI attachTransform;
        /// the Meta equivalent is wired when hand-grab poses are authored).
        /// </summary>
        public Transform GetAttachTransform() => _grabAnchor != null ? _grabAnchor : transform;

#if UNITY_EDITOR
        private void OnDrawGizmosSelected()
        {
            DrawAnchor(_grabAnchor,       Color.yellow,  "Grab");
            DrawAnchor(_snapAnchor,       Color.cyan,    "Snap");
            DrawAnchor(_interactionPivot, Color.magenta, "Pivot");
            DrawAnchor(_physicsRoot,      Color.green,   "CoM");
            DrawAnchor(_socketReference,  Color.white,   "Socket");
        }

        private static void DrawAnchor(Transform t, Color c, string label)
        {
            if (t == null) return;
            Gizmos.color = c;
            Gizmos.DrawSphere(t.position, 0.008f);
            UnityEditor.Handles.Label(t.position + Vector3.up * 0.015f, label);
        }
#endif
    }
}
