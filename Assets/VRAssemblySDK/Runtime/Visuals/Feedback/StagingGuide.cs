using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using VRAssemblySDK.Core;
using VRAssemblySDK.Visuals.Ghost;

namespace VRAssemblySDK.Visuals.Feedback
{
    /// <summary>
    /// Shows WHERE a removed part goes on the tray/table: a minimal cyan arrow hovering above the
    /// part's staging slot, pointing down at it (the translucent part ghost at the slot comes from
    /// <see cref="Sequence.AssemblyStepGuide"/>).
    ///
    /// The arrow appears once the part has been taken OUT of its socket during a Remove step, and
    /// disappears when the part is parked (or the step/session changes).
    ///
    /// ARCHITECTURE: a pure consumer of <see cref="AssemblySessionManager"/> events (removed / staged /
    /// unstaged / step advanced / reset). It owns no procedure state and never moves a part.
    /// </summary>
    [AddComponentMenu("VR Assembly SDK/Staging Guide")]
    public class StagingGuide : MonoBehaviour
    {
        [Header("Reference (auto-found if empty)")]
        [SerializeField] private AssemblySessionManager _sessionManager;

        [Header("Look")]
        [SerializeField] private Color _color = new Color(0.31f, 0.82f, 0.90f, 0.95f);   // focus cyan
        [Tooltip("Uniform scale of the arrow (1 = about 10 cm tall).")]
        [SerializeField, Range(0.5f, 3f)] private float _scale = 1f;
        [Tooltip("Gap between the top of the part and the arrow tip.")]
        [SerializeField] private float _gap = 0.04f;

        [Header("Motion (kept small and slow for comfort)")]
        [SerializeField] private float _bobAmplitude = 0.012f;
        [SerializeField] private float _bobHz = 1.1f;

        private sealed class Arrow
        {
            public GameObject Root;
            public Transform  Anchor;     // slot centre (XRIAttach, else SnapTransform)
            public float      Lift;       // half the part's size + gap
        }

        private readonly Dictionary<string, Arrow> _active = new(4);
        private readonly Queue<Arrow> _pool = new(4);
        private readonly Dictionary<string, AssemblablePart> _parts = new(16);

        private Material _material;
        private bool _initialized;

        /// <summary>Number of arrows currently shown.</summary>
        public int ActiveArrowCount => _active.Count;

        /// <summary>World position of the arrow TIP for a part, or null when none is shown.</summary>
        public Vector3? ArrowTip(string partID) =>
            _active.TryGetValue(partID, out var a) ? a.Root.transform.position : (Vector3?)null;

        // ── Lifecycle ─────────────────────────────────────────────────────

        private void Start() => Initialize();

        /// <summary>Finds the session and subscribes (idempotent; also called by Start).</summary>
        public void Initialize()
        {
            if (_initialized) return;
            if (_sessionManager == null) _sessionManager = FindAnyObjectByType<AssemblySessionManager>();
            if (_sessionManager == null)
            {
                SDKLog.Warn("[VRAssemblySDK] StagingGuide: no AssemblySessionManager in the scene; no arrows will be shown.", this);
                return;
            }

            foreach (var part in FindObjectsByType<AssemblablePart>(FindObjectsSortMode.None))
                if (!string.IsNullOrEmpty(part.PartID)) _parts[part.PartID] = part;

            _sessionManager.OnStepAdvanced        += HandleStepAdvanced;
            _sessionManager.OnSessionCompleted    += HideAll;
            _sessionManager.OnSessionReset        += HandleSessionReset;
            _sessionManager.OnSessionBegan        += Refresh;
            _sessionManager.OnPartRemovedFromSocket += HandlePartChanged;
            _sessionManager.OnPartStaged          += HandlePartChanged;
            _sessionManager.OnPartUnstaged        += HandlePartChanged;
            _initialized = true;

            Refresh();
        }

        private void OnDestroy()
        {
            if (_sessionManager != null && _initialized)
            {
                _sessionManager.OnStepAdvanced        -= HandleStepAdvanced;
                _sessionManager.OnSessionCompleted    -= HideAll;
                _sessionManager.OnSessionReset        -= HandleSessionReset;
                _sessionManager.OnSessionBegan        -= Refresh;
                _sessionManager.OnPartRemovedFromSocket -= HandlePartChanged;
                _sessionManager.OnPartStaged          -= HandlePartChanged;
                _sessionManager.OnPartUnstaged        -= HandlePartChanged;
            }
            foreach (var a in _active.Values) UnityObjectUtil.SafeDestroy(a.Root);
            foreach (var a in _pool)          UnityObjectUtil.SafeDestroy(a.Root);
            UnityObjectUtil.SafeDestroy(_material);
        }

        // ── Event handlers ────────────────────────────────────────────────

        private void HandleStepAdvanced(int completed, int next, bool complete) => Refresh();
        private void HandlePartChanged(string partID) => Refresh();

        private void HandleSessionReset()
        {
            HideAll();
            // OnSessionReset fires BEFORE BeginSession resets the step cursor — refresh a frame later.
            if (isActiveAndEnabled) StartCoroutine(RefreshNextFrame());
        }

        private IEnumerator RefreshNextFrame()
        {
            yield return null;
            Refresh();
        }

        // ── Core ──────────────────────────────────────────────────────────

        /// <summary>Rebuilds the set of arrows from the current session state.</summary>
        public void Refresh()
        {
            HideAll();
            if (!_initialized || _sessionManager == null || _sessionManager.IsComplete) return;

            var def = _sessionManager.Definition;
            if (def == null || def.mode != AssemblyMode.Ordered || def.steps == null) return;

            int index = _sessionManager.CurrentStepIndex;
            if (index < 0 || index >= def.steps.Count) return;

            var step = def.steps[index];
            if (step.action != StepAction.Remove || step.requiredPartIDs == null) return;

            foreach (var partID in step.requiredPartIDs)
            {
                if (_sessionManager.IsPartSnapped(partID)) continue;   // still installed — nothing to point at yet
                if (_sessionManager.IsPartStaged(partID)) continue;    // already parked
                if (!_sessionManager.TryGetStagingSocketForPart(partID, out var slot)) continue;
                if (!_parts.TryGetValue(partID, out var part)) continue;

                Show(partID, part, slot);
            }
        }

        private void Show(string partID, AssemblablePart part, AssemblySocket slot)
        {
            var arrow = _pool.Count > 0 ? _pool.Dequeue() : CreateArrow();

            Transform centre = slot.transform.Find("XRIAttach");   // bounds-centre of the part at the slot
            arrow.Anchor = centre != null ? centre : slot.SnapTransform;
            arrow.Lift   = HalfSize(part) + _gap;
            arrow.Root.transform.localScale = Vector3.one * _scale;
            arrow.Root.SetActive(true);
            Place(arrow, 0f);

            _active[partID] = arrow;
        }

        private void HideAll()
        {
            foreach (var a in _active.Values)
            {
                a.Root.SetActive(false);
                _pool.Enqueue(a);
            }
            _active.Clear();
        }

        // ── Per-frame: gentle bob, only while an arrow is visible ─────────

        private void Update()
        {
            if (_active.Count == 0) return;

            float bob = Mathf.Sin(Time.unscaledTime * _bobHz * Mathf.PI * 2f) * _bobAmplitude;
            foreach (var a in _active.Values) Place(a, bob);
        }

        // The tip sits above the slot, so the arrow "points down onto" the ghost.
        private void Place(Arrow a, float bob)
        {
            if (a.Anchor == null) return;
            a.Root.transform.position = a.Anchor.position + Vector3.up * (a.Lift + bob);
        }

        // ── Construction ──────────────────────────────────────────────────

        private Arrow CreateArrow()
        {
            if (_material == null)
                _material = GhostMaterialUtility.CreateFallback(_color, "[SDK] StagingArrow", doubleSided: true);

            var go = new GameObject("[SDK] StagingArrow");
            // Deliberately NOT parented: a scaled parent would resize the arrow. Destroyed in OnDestroy.
            go.AddComponent<MeshFilter>().sharedMesh = ArrowMesh.Get();

            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _material;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;

            go.SetActive(false);
            return new Arrow { Root = go };
        }

        // Half of the part's largest visible dimension — orientation-independent, so the arrow clears
        // the ghost whichever way the part rests on the tray.
        private static float HalfSize(AssemblablePart part)
        {
            var renderers = part.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return 0.05f;

            Bounds b = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
            return Mathf.Max(b.size.x, b.size.y, b.size.z) * 0.5f;
        }
    }
}
