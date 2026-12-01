using UnityEngine;
using VRAssemblySDK.Core;
using VRAssemblySDK.StateMachine;

namespace VRAssemblySDK.Visuals.Feedback
{
    /// <summary>
    /// Renders a snap guide visual (axis lines + approach arrow) when a part
    /// is hovering a socket.
    ///
    /// Uses Unity's LineRenderer in URP-compatible mode (no custom passes).
    /// Two LineRenderers are maintained on a pooled child GameObject:
    ///   - A 3-axis cross centred on the socket snap transform.
    ///   - A dashed approach arrow from the current part position toward the socket.
    ///
    /// PERFORMANCE:
    ///   LineRenderer draw calls are negligible compared to geometry. Guides are
    ///   only active when a part is in HoveringSocket / Snapping state.
    ///   Both renderers use a 2-vertex or 6-vertex path — no dynamic array resizing.
    /// </summary>
    [RequireComponent(typeof(AssemblablePart))]
    public class SnapGuideRenderer : MonoBehaviour
    {
        // ── Inspector ──────────────────────────────────────────────────────

        [Header("Settings")]
        [SerializeField] private SnapGuideSettings _settings;

        // ── Internal ───────────────────────────────────────────────────────

        private AssemblablePart        _part;
        private PartInteractionBridge  _bridge;
        private GameObject             _guideRoot;
        private LineRenderer           _axisRenderer;    // 6 points for X/Y/Z cross
        private LineRenderer           _arrowRenderer;   // 2 points: part → socket

        private bool _guidesVisible;

        // ── Lifecycle ──────────────────────────────────────────────────────

        private void Awake()
        {
            _part   = GetComponent<AssemblablePart>();
            _bridge = GetComponent<PartInteractionBridge>();
            BuildGuideRenderers();
        }

        private void OnEnable()
        {
            AssemblablePart.OnAnyStateChanged += HandleStateChanged;
        }

        private void OnDisable()
        {
            AssemblablePart.OnAnyStateChanged -= HandleStateChanged;
            SetGuidesVisible(false);
        }

        private void LateUpdate()
        {
            if (!_guidesVisible) return;
            if (_bridge?.PendingSocket == null) return;

            UpdateGuides(_bridge.PendingSocket.SnapTransform);
        }

        // ── Internal helpers ───────────────────────────────────────────────

        private void HandleStateChanged(
            AssemblablePart part,
            AssemblyPartState previous,
            AssemblyPartState next)
        {
            if (part != _part) return;

            bool show = next == AssemblyPartState.HoveringSocket
                     || next == AssemblyPartState.Snapping;
            SetGuidesVisible(show);
        }

        private void SetGuidesVisible(bool visible)
        {
            _guidesVisible = visible;
            if (_guideRoot != null)
                _guideRoot.SetActive(visible);
        }

        private void UpdateGuides(Transform snapTransform)
        {
            if (_settings == null) return;

            float axisLen = _settings.axisLength;

            // Axis cross centred on snap transform (XYZ)
            Vector3 c = snapTransform.position;
            _axisRenderer.SetPositions(new Vector3[]
            {
                c - snapTransform.right   * axisLen, c + snapTransform.right   * axisLen,
                c - snapTransform.up      * axisLen, c + snapTransform.up      * axisLen,
                c - snapTransform.forward * axisLen, c + snapTransform.forward * axisLen
            });

            // Approach arrow from part grab anchor (or transform root) toward socket
            Vector3 from = transform.position;
            Vector3 to   = c;
            _arrowRenderer.SetPositions(new Vector3[] { from, to });

            // Lerp colour based on proximity
            float dist  = Vector3.Distance(from, to);
            float t     = Mathf.Clamp01(1f - dist / (_settings.maxSnapDistance * 2f));
            Color col   = Color.Lerp(_settings.farColor, _settings.nearColor, t);
            _axisRenderer.startColor  = col;
            _axisRenderer.endColor    = col;
            _arrowRenderer.startColor = col;
            _arrowRenderer.endColor   = col;
        }

        private void BuildGuideRenderers()
        {
            _guideRoot = new GameObject("[SDK] SnapGuide");
            _guideRoot.transform.SetParent(transform.parent, false);
            _guideRoot.SetActive(false);

            // Axis cross renderer — 6 positions, 3 separate lines via positionCount
            _axisRenderer = CreateLineRenderer("AxisGuide", 6);
            _axisRenderer.loop = false;

            // Arrow renderer — 2 positions
            _arrowRenderer = CreateLineRenderer("ArrowGuide", 2);
            _arrowRenderer.loop = false;
        }

        private LineRenderer CreateLineRenderer(string childName, int positionCount)
        {
            var go = new GameObject(childName);
            go.transform.SetParent(_guideRoot.transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace    = true;
            lr.positionCount    = positionCount;
            lr.numCapVertices   = 2;
            lr.numCornerVertices = 2;

            if (_settings != null)
            {
                lr.widthMultiplier = _settings.lineWidth;
                lr.material = _settings.guideMaterial;
            }

            return lr;
        }
    }
}
