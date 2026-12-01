using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using VRAssemblySDK.Core;
using VRAssemblySDK.Interfaces;
using VRAssemblySDK.StateMachine;

namespace VRAssemblySDK.Visuals.Ghost
{
    /// <summary>
    /// Manages ghost (placement preview) meshes for all tracked AssemblableParts.
    ///
    /// A ghost is a semi-transparent copy of a part's mesh rendered at the snap
    /// target position while the part is hovering a socket. Colour shifts from
    /// "valid" to "invalid" based on RuntimeAlignmentSolver snap score (or falls
    /// back to binary socket CanAccept).
    ///
    /// URP COMPATIBILITY:
    ///   Ghost materials use a URP-compatible Transparent/Fade shader variant.
    ///   The system renders via standard MeshRenderer — no Graphics.DrawMesh or
    ///   CommandBuffer calls that require HDRP/Built-in render passes.
    ///
    /// PERFORMANCE:
    ///   Ghosts exist only while a part is in HoveringSocket or Snapping state.
    ///   All ghost GameObjects are pooled and re-used. Meshes are never duplicated;
    ///   the MeshFilter references the original shared mesh.
    /// </summary>
    public class GhostPreviewSystem : MonoBehaviour
    {
        // ── Inspector ──────────────────────────────────────────────────────

        [Header("Ghost Material")]
        [Tooltip("URP Lit material with Surface Type = Transparent. Alpha channel " +
                 "controls ghost opacity. Assigned at runtime from GhostMaterialSettings.")]
        [SerializeField] private Material _ghostMaterialValidURP;

        [SerializeField] private Material _ghostMaterialInvalidURP;

        [Header("Settings Asset")]
        [SerializeField] private GhostMaterialSettings _settings;

        // ── Internal ───────────────────────────────────────────────────────

        // partID → active ghost instance (hover-driven, transient)
        private readonly Dictionary<string, GhostInstance> _activeGhosts = new(32);

        // partID → persistent step-guide ghost. Shown for the current step's
        // parts at their target sockets ("what goes where next"), independent of
        // hover state; hidden when the real part snaps in.
        private readonly Dictionary<string, GhostInstance> _guideGhosts = new(8);

        // Pool of inactive ghost roots
        private readonly Queue<GameObject> _pool = new(8);

        // Generated fallbacks, used when no USABLE material is assigned. An unassigned
        // serialized Material renders ghosts opaque pink; a model's own (opaque)
        // material renders them as a solid white copy — both worse than a generated
        // translucent tint.
        private Material _fallbackValid;
        private Material _fallbackInvalid;
        private bool _warnedValid, _warnedInvalid;

        private static readonly Color ValidTint   = new Color(0.25f, 0.85f, 1.00f, 0.35f);
        private static readonly Color InvalidTint = new Color(0.95f, 0.35f, 0.35f, 0.45f);

        /// <summary>
        /// Picks the ghost material: Inspector override → GhostMaterialSettings asset →
        /// generated tint. An assigned material that is not transparent is rejected
        /// (with a warning naming it) rather than drawn as a solid, untinted copy.
        /// </summary>
        private Material ResolveGhostMaterial(bool valid = true)
        {
            Material assigned = valid ? _ghostMaterialValidURP : _ghostMaterialInvalidURP;
            if (assigned == null && _settings != null)
                assigned = valid ? _settings.validGhostMaterial : _settings.invalidGhostMaterial;

            if (GhostMaterialUtility.IsTransparent(assigned)) return assigned;

            if (assigned != null && !(valid ? _warnedValid : _warnedInvalid))
            {
                if (valid) _warnedValid = true; else _warnedInvalid = true;
                SDKLog.Warn($"[VRAssemblySDK] GhostPreviewSystem: the {(valid ? "valid" : "invalid")} ghost " +
                            $"material '{assigned.name}' is opaque, so ghosts would render as a solid copy. " +
                            "Use a URP Lit/Unlit material with Surface Type = Transparent (not a model's own " +
                            "material). Using a generated translucent tint instead.", this);
            }

            if (valid) return _fallbackValid   != null ? _fallbackValid   : _fallbackValid   = GhostMaterialUtility.CreateFallback(ValidTint,   "[SDK] GhostValid");
            else       return _fallbackInvalid != null ? _fallbackInvalid : _fallbackInvalid = GhostMaterialUtility.CreateFallback(InvalidTint, "[SDK] GhostInvalid");
        }

        // ── Step-guide ghosts (persistent "place me here next" previews) ───

        /// <summary>
        /// Shows a persistent semi-transparent copy of <paramref name="part"/> at
        /// the given world pose (typically its target socket's SnapTransform).
        /// The ghost stays visible through grabs and hovers — it represents the
        /// step goal — and is hidden automatically when the part snaps, so the
        /// real model takes its place seamlessly. Parented under
        /// <paramref name="followTarget"/> (pass the socket transform) so guide
        /// ghosts follow if assembly stations are moved at runtime.
        /// </summary>
        public void ShowGuideGhost(AssemblablePart part, Vector3 position, Quaternion rotation,
                                   Transform followTarget = null, bool stagingTarget = false)
        {
            if (part == null) return;
            if (_guideGhosts.ContainsKey(part.PartID)) return;

            var ghostRoot = AcquireFromPool();
            ghostRoot.SetActive(true);

            var instance = new GhostInstance(ghostRoot) { StagingTarget = stagingTarget };
            instance.BuildFrom(part.gameObject, ResolveGhostMaterial());

            ghostRoot.transform.SetPositionAndRotation(position, rotation);
            if (followTarget != null)
                ghostRoot.transform.SetParent(followTarget, worldPositionStays: true);

            _guideGhosts[part.PartID] = instance;
        }

        /// <summary>True while a step-guide ghost is shown for this part.</summary>
        public bool HasGuideGhost(string partID) => _guideGhosts.ContainsKey(partID);

        /// <summary>Plain-text description of the ghost configuration and live ghosts, for diagnostics reports.</summary>
        public string Describe()
        {
            string Mat(Material m) => m == null ? "none" : $"{m.name} (shader {(m.shader != null ? m.shader.name : "?")}, transparent={GhostMaterialUtility.IsTransparent(m)})";
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"valid material (inspector):   {Mat(_ghostMaterialValidURP)}");
            sb.AppendLine($"invalid material (inspector): {Mat(_ghostMaterialInvalidURP)}");
            sb.AppendLine($"settings asset: {(_settings != null ? _settings.name : "none")}" +
                          (_settings != null ? $" (valid {Mat(_settings.validGhostMaterial)}; invalid {Mat(_settings.invalidGhostMaterial)})" : ""));
            sb.AppendLine($"live ghosts: {_activeGhosts.Count} hover, {_guideGhosts.Count} guide");
            foreach (var kv in _guideGhosts)
                sb.AppendLine($"  guide '{kv.Key}' at {kv.Value.Root.transform.position:F3}, tray={kv.Value.StagingTarget}, visible={kv.Value.IsVisible}");
            foreach (var kv in _activeGhosts)
                sb.AppendLine($"  hover '{kv.Key}' at {kv.Value.Root.transform.position:F3}");
            return sb.ToString().TrimEnd();
        }

        /// <summary>The transform of the hover (proximity) ghost for this part, or null.</summary>
        public Transform GetHoverGhostTransform(string partID) =>
            _activeGhosts.TryGetValue(partID, out var g) ? g.Root.transform : null;

        /// <summary>True while the step-guide ghost for this part is actually drawn (not hidden behind a hover ghost).</summary>
        public bool IsGuideGhostVisible(string partID) =>
            _guideGhosts.TryGetValue(partID, out var g) && g.IsVisible;

        public void HideGuideGhost(string partID)
        {
            if (!_guideGhosts.TryGetValue(partID, out var ghost)) return;

            _guideGhosts.Remove(partID);
            ghost.Root.transform.SetParent(null, worldPositionStays: false);
            ClearGhostChildren(ghost.Root);
            ghost.Root.SetActive(false);
            _pool.Enqueue(ghost.Root);
        }

        public void HideAllGuideGhosts()
        {
            // Copy keys — HideGuideGhost mutates the dictionary.
            var ids = new List<string>(_guideGhosts.Keys);
            foreach (var id in ids) HideGuideGhost(id);
        }

        // ── Lifecycle ──────────────────────────────────────────────────────

        private void OnEnable()
        {
            AssemblablePart.OnAnyStateChanged += HandlePartStateChanged;
        }

        private void OnDisable()
        {
            AssemblablePart.OnAnyStateChanged -= HandlePartStateChanged;
            HideAllGhosts();
        }

        // ── Event handler ──────────────────────────────────────────────────

        private void HandlePartStateChanged(
            AssemblablePart part,
            AssemblyPartState previous,
            AssemblyPartState next)
        {
            switch (next)
            {
                case AssemblyPartState.HoveringSocket:
                    ShowGhost(part);
                    break;

                case AssemblyPartState.Snapping:
                case AssemblyPartState.Snapped:
                    // Real model is arriving — retire the hover ghost, and the step-guide ghost
                    // IF the part reached the kind of place that ghost stands for. A part being
                    // seated or armed in its install socket (a Remove step starts that way) must not
                    // hide the ghost showing its TRAY slot, nor parking on the tray hide an install ghost.
                    HideGhost(part.PartID);
                    if (_guideGhosts.TryGetValue(part.PartID, out var guide) &&
                        guide.StagingTarget == (part.CurrentSocket != null && part.CurrentSocket.IsStaging))
                        HideGuideGhost(part.PartID);
                    break;

                case AssemblyPartState.Grabbed:
                case AssemblyPartState.Idle:
                case AssemblyPartState.Hovered:
                    // Hover ghost only — the step-guide ghost stays visible while
                    // the player carries the part toward it (it IS the target).
                    HideGhost(part.PartID);
                    break;
            }
        }

        // ── Public API ─────────────────────────────────────────────────────

        /// <summary>
        /// Update ghost validity colour from an external snap score (0–1).
        /// Called each frame by GhostScoreUpdater when alignment score changes.
        /// </summary>
        public void UpdateGhostScore(string partID, float score)
        {
            if (!_activeGhosts.TryGetValue(partID, out var ghost)) return;

            bool valid = score >= (_settings != null ? _settings.validScoreThreshold : 0.6f);
            ghost.SetValid(
                valid,
                ResolveGhostMaterial(true),
                ResolveGhostMaterial(false));
        }

        /// <summary>
        /// Reposition ghost to follow socket snap transform.
        /// Called by GhostScoreUpdater each frame the ghost is active.
        /// </summary>
        public void UpdateGhostTransform(string partID, Vector3 position, Quaternion rotation)
        {
            if (!_activeGhosts.TryGetValue(partID, out var ghost)) return;
            ghost.Root.transform.SetPositionAndRotation(position, rotation);
        }

        // ── Internal helpers ───────────────────────────────────────────────

        private void ShowGhost(AssemblablePart part)
        {
            if (_activeGhosts.ContainsKey(part.PartID)) return;

            // The part records the socket it is hovering before entering HoveringSocket. Without a target
            // pose the ghost would sit at the world origin (a stray second ghost "in the corner") — so
            // show nothing rather than a misplaced ghost.
            var socket = part.CurrentSocket;
            var target = socket != null ? socket.SnapTransform : null;
            if (target == null) return;

            var ghostRoot = AcquireFromPool();
            ghostRoot.SetActive(true);

            var instance = new GhostInstance(ghostRoot) { Target = target };
            instance.BuildFrom(part.gameObject, ResolveGhostMaterial());
            ghostRoot.transform.SetPositionAndRotation(target.position, target.rotation);

            // A persistent guide ghost for the SAME kind of target is already drawn at this exact pose;
            // show only one of the two (the hover ghost carries the valid/invalid colour).
            if (_guideGhosts.TryGetValue(part.PartID, out var guide) && guide.StagingTarget == socket.IsStaging)
            {
                guide.SetVisible(false);
                instance.SuppressedGuide = guide;
            }

            _activeGhosts[part.PartID] = instance;
        }

        // Keeps each hover ghost on its target, so the ghost system works without GhostScoreUpdater.
        private void Update()
        {
            if (_activeGhosts.Count == 0) return;
            foreach (var ghost in _activeGhosts.Values)
                if (ghost.Target != null)
                    ghost.Root.transform.SetPositionAndRotation(ghost.Target.position, ghost.Target.rotation);
        }

        private void HideGhost(string partID)
        {
            if (!_activeGhosts.TryGetValue(partID, out var ghost)) return;

            // Give the persistent guide ghost back (unless it was retired in the meantime).
            if (ghost.SuppressedGuide != null && _guideGhosts.TryGetValue(partID, out var guide) &&
                ReferenceEquals(guide, ghost.SuppressedGuide))
                guide.SetVisible(true);

            _activeGhosts.Remove(partID);
            ClearGhostChildren(ghost.Root);
            ghost.Root.SetActive(false);
            _pool.Enqueue(ghost.Root);
        }

        private void HideAllGhosts()
        {
            foreach (var kv in _activeGhosts)
            {
                kv.Value.SuppressedGuide?.SetVisible(true);
                ClearGhostChildren(kv.Value.Root);
                kv.Value.Root.SetActive(false);
                _pool.Enqueue(kv.Value.Root);
            }
            _activeGhosts.Clear();
        }

        private GameObject AcquireFromPool()
        {
            if (_pool.Count > 0) return _pool.Dequeue();

            var go = new GameObject("[SDK] GhostRoot");
            go.SetActive(false);
            return go;
        }

        private static void ClearGhostChildren(GameObject root)
        {
            // Backwards: DestroyImmediate (Edit mode) removes the child from the list while we walk it.
            for (int i = root.transform.childCount - 1; i >= 0; i--)
                UnityObjectUtil.SafeDestroy(root.transform.GetChild(i).gameObject);
        }

        // ── Nested types ───────────────────────────────────────────────────

        private class GhostInstance
        {
            public GameObject Root { get; }
            /// <summary>True for a guide ghost standing for a tray/table slot rather than an install socket.</summary>
            public bool StagingTarget { get; set; }

            /// <summary>Pose this (hover) ghost follows, or null.</summary>
            public Transform Target { get; set; }

            /// <summary>The guide ghost hidden while this hover ghost is showing the same target.</summary>
            public GhostInstance SuppressedGuide { get; set; }

            public bool IsVisible
            {
                get { foreach (var r in _renderers) if (r != null && r.enabled) return true; return false; }
            }

            public void SetVisible(bool visible)
            {
                foreach (var r in _renderers) if (r != null) r.enabled = visible;
            }
            private readonly List<MeshRenderer> _renderers = new(8);

            public GhostInstance(GameObject root)
            {
                Root = root;
            }

            /// <summary>Clones mesh hierarchy under Root using ghostMaterial.</summary>
            public void BuildFrom(GameObject source, Material ghostMaterial)
            {
                _renderers.Clear();

                // The ghost is a FLAT list of mesh nodes under Root. Each node's
                // pose must therefore be the mesh's pose RELATIVE TO THE PART ROOT
                // (full chain composed via matrices) — copying only the node's own
                // localPosition/Rotation/Scale drops every intermediate transform
                // (FBX import scale, −90° root rotation, group offsets) and renders
                // the ghost as squashed slivers.
                Matrix4x4 rootWorldToLocal = source.transform.worldToLocalMatrix;
                BuildRecursive(source.transform, rootWorldToLocal, Root.transform, ghostMaterial);

                // Node poses are in part-root space, so Root's world scale must
                // equal the part root's world scale for correct reconstruction.
                // (Root lives at scene top level, so localScale == world scale.)
                Root.transform.localScale = source.transform.lossyScale;
            }

            private void BuildRecursive(
                Transform src,
                Matrix4x4 rootWorldToLocal,
                Transform parent,
                Material mat)
            {
                var mf = src.GetComponent<MeshFilter>();
                var mr = src.GetComponent<MeshRenderer>();

                if (mf != null && mr != null && mf.sharedMesh != null)
                {
                    var node = new GameObject(src.name + "_ghost");
                    node.transform.SetParent(parent, false);

                    // Full pose of this mesh relative to the part root.
                    Matrix4x4 rel = rootWorldToLocal * src.localToWorldMatrix;
                    node.transform.localPosition = rel.GetPosition();
                    node.transform.localRotation = rel.rotation;
                    node.transform.localScale    = rel.lossyScale;

                    node.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                    var newMr = node.AddComponent<MeshRenderer>();
                    // Fill all material slots with the ghost material
                    var mats = new Material[mr.sharedMaterials.Length];
                    for (int i = 0; i < mats.Length; i++) mats[i] = mat;
                    newMr.sharedMaterials = mats;
                    newMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    newMr.receiveShadows = false;
                    _renderers.Add(newMr);
                }

                foreach (Transform child in src)
                    BuildRecursive(child, rootWorldToLocal, parent, mat);
            }

            public void SetValid(bool valid, Material validMat, Material invalidMat)
            {
                var mat = valid ? validMat : invalidMat;
                if (mat == null) return;
                foreach (var r in _renderers)
                {
                    var mats = r.sharedMaterials;
                    for (int i = 0; i < mats.Length; i++) mats[i] = mat;
                    r.sharedMaterials = mats;
                }
            }
        }
    }
}
