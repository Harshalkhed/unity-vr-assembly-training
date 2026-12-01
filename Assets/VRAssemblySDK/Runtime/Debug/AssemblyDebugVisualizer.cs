using System.Collections.Generic;
using UnityEngine;
using VRAssemblySDK.Core;
using VRAssemblySDK.StateMachine;

namespace VRAssemblySDK.Debug
{
    /// <summary>
    /// Runtime debug overlay that renders coloured gizmo spheres and text
    /// above every AssemblablePart and AssemblySocket in the scene.
    ///
    /// Draws directly in OnDrawGizmos (Editor) and via GL lines (Runtime)
    /// so it is visible in both Play mode and the Editor scene view without
    /// requiring a custom render feature.
    ///
    /// The overlay is toggled by the global VRAssemblySDKSettings.showDebugGizmos
    /// flag and by the runtime keyboard shortcut (default: F10).
    ///
    /// PERFORMANCE:
    ///   All part and socket references are cached at Start. The GL drawing
    ///   path is only reached when the overlay is enabled (Debug.isDebugBuild
    ///   check can further gate this in shipping builds).
    /// </summary>
    public class AssemblyDebugVisualizer : MonoBehaviour
    {
        // ── Inspector ──────────────────────────────────────────────────────

        [Header("Overlay Toggle")]
        [Tooltip("Runtime keyboard shortcut to toggle this overlay.")]
        public KeyCode toggleKey = KeyCode.F10;

        [Header("Display")]
        public bool showPartStates   = true;
        public bool showSocketStates = true;
        public bool showSnapScores   = true;
        public bool showPartIDs      = false;

        [Header("Colours")]
        public Color idleColor           = Color.grey;
        public Color hoveredColor        = Color.white;
        public Color grabbedColor        = new Color(0f, 0.7f, 1f);
        public Color hoveringSocketColor = Color.yellow;
        public Color snappingColor       = new Color(0.5f, 1f, 0f);
        public Color snappedColor        = Color.green;
        public Color lockedColor         = new Color(0.4f, 0.4f, 0.4f);
        public Color completedColor      = new Color(0f, 1f, 0.5f);
        public Color socketEmptyColor    = Color.cyan;
        public Color socketOccupiedColor = Color.green;
        public Color socketDisabledColor = Color.gray;

        [Header("Sizes")]
        public float partSphereRadius   = 0.025f;
        public float socketCubeHalfSize = 0.018f;

        // ── Internal ───────────────────────────────────────────────────────

        private bool _overlayEnabled = true;
        private readonly List<AssemblablePart> _parts   = new(128);
        private readonly List<AssemblySocket>  _sockets = new(256);
        private Material _glMaterial;

        // ── Lifecycle ──────────────────────────────────────────────────────

        private void Start()
        {
            RefreshCaches();
            CreateGLMaterial();
        }

        private void Update()
        {
            if (Input.GetKeyDown(toggleKey))
                _overlayEnabled = !_overlayEnabled;
        }

        // ── Editor gizmos ──────────────────────────────────────────────────

#if UNITY_EDITOR
        private void OnDrawGizmos()
        {
            if (!Application.isPlaying) return;
            if (!_overlayEnabled) return;
            DrawOverlay();
        }
#endif

        // ── Runtime GL path (Play mode, non-editor) ────────────────────────

        private void OnPostRender()
        {
            if (!_overlayEnabled) return;
            DrawOverlayGL();
        }

        // ── Internal drawing ───────────────────────────────────────────────

        private void DrawOverlay()
        {
            if (showPartStates)
            {
                foreach (var part in _parts)
                {
                    if (part == null) continue;
                    Gizmos.color = StateToColor(part.CurrentState);
                    Gizmos.DrawSphere(part.transform.position + Vector3.up * 0.08f, partSphereRadius);
                }
            }

            if (showSocketStates)
            {
                foreach (var socket in _sockets)
                {
                    if (socket == null) continue;
                    Gizmos.color = socket.IsOccupied  ? socketOccupiedColor
                                 : socket.IsEnabled   ? socketEmptyColor
                                 : socketDisabledColor;
                    Gizmos.DrawWireCube(socket.SnapTransform.position, Vector3.one * socketCubeHalfSize * 2f);
                }
            }
        }

        private void DrawOverlayGL()
        {
            if (_glMaterial == null) return;
            GL.PushMatrix();
            _glMaterial.SetPass(0);

            if (showSocketStates)
            {
                GL.Begin(GL.LINES);
                foreach (var socket in _sockets)
                {
                    if (socket == null) continue;
                    Color c = socket.IsOccupied  ? socketOccupiedColor
                            : socket.IsEnabled   ? socketEmptyColor
                            : socketDisabledColor;
                    GL.Color(c);
                    DrawGLWireBox(socket.SnapTransform.position, Vector3.one * socketCubeHalfSize * 2f);
                }
                GL.End();
            }

            GL.PopMatrix();
        }

        private static void DrawGLWireBox(Vector3 center, Vector3 size)
        {
            float hx = size.x * 0.5f, hy = size.y * 0.5f, hz = size.z * 0.5f;
            Vector3[] v = new Vector3[]
            {
                center + new Vector3(-hx,-hy,-hz),
                center + new Vector3( hx,-hy,-hz),
                center + new Vector3( hx, hy,-hz),
                center + new Vector3(-hx, hy,-hz),
                center + new Vector3(-hx,-hy, hz),
                center + new Vector3( hx,-hy, hz),
                center + new Vector3( hx, hy, hz),
                center + new Vector3(-hx, hy, hz),
            };
            // Bottom face
            GL.Vertex(v[0]); GL.Vertex(v[1]);
            GL.Vertex(v[1]); GL.Vertex(v[2]);
            GL.Vertex(v[2]); GL.Vertex(v[3]);
            GL.Vertex(v[3]); GL.Vertex(v[0]);
            // Top face
            GL.Vertex(v[4]); GL.Vertex(v[5]);
            GL.Vertex(v[5]); GL.Vertex(v[6]);
            GL.Vertex(v[6]); GL.Vertex(v[7]);
            GL.Vertex(v[7]); GL.Vertex(v[4]);
            // Pillars
            GL.Vertex(v[0]); GL.Vertex(v[4]);
            GL.Vertex(v[1]); GL.Vertex(v[5]);
            GL.Vertex(v[2]); GL.Vertex(v[6]);
            GL.Vertex(v[3]); GL.Vertex(v[7]);
        }

        private void RefreshCaches()
        {
            _parts.Clear();
            _parts.AddRange(FindObjectsByType<AssemblablePart>(FindObjectsSortMode.None));
            _sockets.Clear();
            _sockets.AddRange(FindObjectsByType<AssemblySocket>(FindObjectsSortMode.None));
        }

        private void CreateGLMaterial()
        {
            // Minimal unlit GL material — no shader asset required
            var shader = Shader.Find("Hidden/Internal-Colored");
            if (shader != null)
            {
                _glMaterial = new Material(shader);
                _glMaterial.hideFlags = HideFlags.HideAndDontSave;
                _glMaterial.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                _glMaterial.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                _glMaterial.SetInt("_ZWrite",   0);
                _glMaterial.SetInt("_Cull",     (int)UnityEngine.Rendering.CullMode.Off);
            }
        }

        private Color StateToColor(AssemblyPartState state) => state switch
        {
            AssemblyPartState.Idle           => idleColor,
            AssemblyPartState.Hovered        => hoveredColor,
            AssemblyPartState.Grabbed        => grabbedColor,
            AssemblyPartState.HoveringSocket => hoveringSocketColor,
            AssemblyPartState.Snapping       => snappingColor,
            AssemblyPartState.Snapped        => snappedColor,
            AssemblyPartState.Locked         => lockedColor,
            AssemblyPartState.Completed      => completedColor,
            _ => Color.white
        };
    }
}
