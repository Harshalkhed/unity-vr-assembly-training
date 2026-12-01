using System.Collections.Generic;
using UnityEngine;
using VRAssemblySDK.Core;
using VRAssemblySDK.StateMachine;

namespace VRAssemblySDK.Visuals.Highlight
{
    /// <summary>
    /// Manages per-part visual highlighting for Hovered, Grabbed, HoveringSocket,
    /// Snapped, and Locked states.
    ///
    /// URP APPROACH:
    ///   True full-screen outline passes (e.g. RenderFeature stencil outlines) require
    ///   a custom ScriptableRendererFeature and are project-specific. To avoid forcing
    ///   a mandatory renderer feature on every project, this system uses a secondary
    ///   mesh layer approach that is universally compatible with URP:
    ///
    ///     1. For each highlighted part a "shell" mesh is added on the Highlight layer.
    ///     2. A shell material (URP/Lit with inverted normals, Surface = Opaque,
    ///        slight vertex extrusion via _OutlineWidth) renders slightly outside the
    ///        original mesh — the classic inverted-hull outline technique.
    ///     3. This renders correctly in single-pass stereo and Forward+ URP.
    ///     4. Projects that DO have a custom outline renderer feature can opt out of
    ///        the hull approach by setting useInvertedHullOutline = false in
    ///        HighlightSettings and driving colour changes only.
    ///
    /// PERFORMANCE:
    ///   Shell meshes are pooled per-part. The per-frame cost is the draw call for
    ///   each active highlighted part shell — typically 1–2 at any given time in
    ///   a single-user session.
    ///
    /// INTEGRATION:
    ///   Drop <see cref="PartHighlightController"/> on each AssemblablePart prefab,
    ///   or let the Phase 2 editor tool add it automatically.
    /// </summary>
    public class HighlightSystem : MonoBehaviour
    {
        // ── Singleton (scene-scoped) ───────────────────────────────────────

        public static HighlightSystem Instance { get; private set; }

        // ── Inspector ──────────────────────────────────────────────────────

        [Header("Settings")]
        [SerializeField] private HighlightSettings _settings;

        // ── Internal ───────────────────────────────────────────────────────

        // partID → active shell instance
        private readonly Dictionary<string, ShellInstance> _activeShells = new(16);

        // ── Lifecycle ──────────────────────────────────────────────────────

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void OnEnable()
        {
            AssemblablePart.OnAnyStateChanged += HandleStateChanged;
        }

        private void OnDisable()
        {
            AssemblablePart.OnAnyStateChanged -= HandleStateChanged;
        }

        // ── Public API ─────────────────────────────────────────────────────

        /// <summary>Apply a highlight state to a part directly (e.g. from editor tooling).</summary>
        public void SetHighlight(AssemblablePart part, HighlightState state)
        {
            if (part == null) return;
            ApplyHighlight(part, state);
        }

        public void ClearHighlight(AssemblablePart part)
        {
            if (part == null) return;
            RemoveShell(part.PartID);
        }

        // ── Event handler ──────────────────────────────────────────────────

        private void HandleStateChanged(
            AssemblablePart part,
            AssemblyPartState previous,
            AssemblyPartState next)
        {
            var highlightState = MapPartStateToHighlight(next);
            if (highlightState == HighlightState.None)
                RemoveShell(part.PartID);
            else
                ApplyHighlight(part, highlightState);
        }

        // ── Internal helpers ───────────────────────────────────────────────

        private void ApplyHighlight(AssemblablePart part, HighlightState state)
        {
            if (_settings == null) return;

            Color targetColor = state switch
            {
                HighlightState.Hovered        => _settings.hoverColor,
                HighlightState.Grabbed        => _settings.grabColor,
                HighlightState.HoveringSocket => _settings.socketHoverColor,
                HighlightState.ValidPlacement => _settings.validPlacementColor,
                HighlightState.InvalidPlacement => _settings.invalidPlacementColor,
                HighlightState.Snapped        => _settings.snappedColor,
                HighlightState.Locked         => _settings.lockedColor,
                _ => Color.clear
            };

            if (_settings.useInvertedHullOutline)
            {
                if (!_activeShells.TryGetValue(part.PartID, out var shell))
                {
                    shell = new ShellInstance(part.gameObject, _settings);
                    _activeShells[part.PartID] = shell;
                }
                shell.SetColor(targetColor);
            }
            else
            {
                // Colour-only mode: tint the part's existing renderers via MaterialPropertyBlock
                ApplyPropertyBlockTint(part.gameObject, targetColor);
            }
        }

        private void RemoveShell(string partID)
        {
            if (_activeShells.TryGetValue(partID, out var shell))
            {
                shell.Destroy();
                _activeShells.Remove(partID);
            }
        }

        private static void ApplyPropertyBlockTint(GameObject root, Color color)
        {
            var block = new MaterialPropertyBlock();
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>())
            {
                r.GetPropertyBlock(block);
                block.SetColor("_BaseColor", color);
                r.SetPropertyBlock(block);
            }
        }

        private static HighlightState MapPartStateToHighlight(AssemblyPartState state) => state switch
        {
            AssemblyPartState.Hovered        => HighlightState.Hovered,
            AssemblyPartState.Grabbed        => HighlightState.Grabbed,
            AssemblyPartState.HoveringSocket => HighlightState.HoveringSocket,
            AssemblyPartState.Snapping       => HighlightState.ValidPlacement,
            AssemblyPartState.Snapped        => HighlightState.Snapped,
            AssemblyPartState.Locked         => HighlightState.Locked,
            _                                => HighlightState.None
        };

        // ── Nested types ───────────────────────────────────────────────────

        private class ShellInstance
        {
            private readonly List<GameObject> _shellMeshes = new(4);
            private readonly MaterialPropertyBlock _block = new();

            public ShellInstance(GameObject source, HighlightSettings settings)
            {
                BuildShell(source.transform, source.transform, settings);
            }

            private void BuildShell(Transform src, Transform sourceRoot, HighlightSettings settings)
            {
                var mf = src.GetComponent<MeshFilter>();
                var mr = src.GetComponent<MeshRenderer>();

                if (mf != null && mr != null && mf.sharedMesh != null
                    && settings.shellMaterial != null)
                {
                    var shell = new GameObject(src.name + "_shell");
                    shell.transform.SetParent(src, false); // child of original so it moves with it
                    shell.transform.localPosition = Vector3.zero;
                    shell.transform.localRotation = Quaternion.identity;
                    shell.transform.localScale    = Vector3.one;

                    shell.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                    var shellMr = shell.AddComponent<MeshRenderer>();
                    var mats = new Material[mr.sharedMaterials.Length];
                    for (int i = 0; i < mats.Length; i++) mats[i] = settings.shellMaterial;
                    shellMr.sharedMaterials = mats;
                    shellMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    shellMr.receiveShadows = false;
                    _shellMeshes.Add(shell);
                }

                foreach (Transform child in src)
                    BuildShell(child, sourceRoot, settings);
            }

            public void SetColor(Color color)
            {
                foreach (var go in _shellMeshes)
                {
                    var mr = go.GetComponent<MeshRenderer>();
                    if (mr == null) continue;
                    mr.GetPropertyBlock(_block);
                    _block.SetColor("_BaseColor", color);
                    mr.SetPropertyBlock(_block);
                }
            }

            public void Destroy()
            {
                foreach (var go in _shellMeshes)
                    if (go != null) UnityEngine.Object.Destroy(go);
                _shellMeshes.Clear();
            }
        }
    }

    // ── Supporting enums ───────────────────────────────────────────────────

    public enum HighlightState
    {
        None,
        Hovered,
        Grabbed,
        HoveringSocket,
        ValidPlacement,
        InvalidPlacement,
        Snapped,
        Locked
    }
}
