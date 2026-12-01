using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using VRAssemblySDK.Attempts;
using VRAssemblySDK.Core;
using VRAssemblySDK.Sequence;

namespace VRAssemblySDK.UI.ProcedureBoard
{
    /// <summary>
    /// Presenter for the floating Procedure Board.
    ///
    /// AUTHORITY: the AssemblySessionManager owns step state. This component only
    /// (a) subscribes to its events, (b) maps state to view-models with
    /// <see cref="ProcedureBoardViewModelFactory"/>, and (c) issues commands back
    /// (<see cref="ConfirmReset"/> → <c>ResetSession</c>, gated through <c>TrainingProgressionSystem.TryRetry</c>
    /// when one is present — see <see cref="_training"/>). It never advances,
    /// completes, or skips a step; a tile shows "DONE" only after the session
    /// reports the step complete. Selection, hint and details are view focus only.
    ///
    /// Zero-wiring: with no views assigned, the board is built from code at
    /// startup (see <see cref="ProcedureBoardBuilder"/>). Tiles come from
    /// <c>AssemblyDefinition.steps</c>, so adding or reordering steps needs no code.
    /// </summary>
    [AddComponentMenu("VR Assembly SDK/UI/Procedure Board Controller")]
    public class ProcedureBoardController : MonoBehaviour
    {
        [Header("Sources (auto-found if empty)")]
        [SerializeField] private AssemblySessionManager _session;
        [Tooltip("Optional. Flags the active step with an ERROR state when a placement error is raised.")]
        [SerializeField] private AssemblyErrorHandler _errors;
        [Tooltip("Optional. When present, RESET goes through its retry gate (TryRetry) instead of resetting " +
                 "unconditionally, and a failed attempt's remediation guidance is shown on the flagged steps.")]
        [SerializeField] private TrainingProgressionSystem _training;

        [Header("Style")]
        [SerializeField] private ProcedureBoardStyleSettings _style;
        [Tooltip("Empty = use the string table's boardTitle (below). Non-empty overrides it for this instance.")]
        [SerializeField] private string _boardTitle = "PROCEDURE BOARD";
        [Tooltip("Board/label chrome text (headers, buttons, badges). Empty = the SDK's English default.")]
        [SerializeField] private BoardStringTable _strings;

        [Header("Views (built automatically when empty)")]
        [SerializeField] internal ProcedureBoardView        _view;
        [SerializeField] internal ProcedureTileList         _tileList;
        [SerializeField] internal ProcedureStepDetailView   _detail;
        [SerializeField] internal ProcedureBoardActionBar   _actions;

        [Header("Placement")]
        [Tooltip("Station/session anchor the board is placed at on start. Empty = leave where authored.")]
        [SerializeField] private Transform _stationAnchor;
        [SerializeField, Range(0.9f, 1.8f)] private float _boardWidthMetres = 1.3f;
        [Tooltip("Distance in front of the learner used by Recenter().")]
        [SerializeField, Range(1.0f, 2.0f)] private float _recenterDistance = 1.5f;
        [Tooltip("Vertical offset from head height used by Recenter().")]
        [SerializeField] private float _recenterHeightOffset = -0.1f;
        [SerializeField] private bool  _startVisible = true;

        // ── View-only focus state (NOT procedure state) ───────────────────
        private readonly List<ProcedureStepViewModel> _steps = new(16);
        private int  _selectedIndex = -1;   // -1 = follow the active step
        private bool _detailsExpanded;
        private bool _hintShown;
        private int  _errorStepIndex = -1;  // mirror of the last error event, cleared on advance/reset

        // Last presented state, re-rendered by Refresh() only when no session is bound.
        private AssemblyDefinition _presentedDefinition;
        private int  _presentedStep;
        private bool _presentedComplete;

        private bool _initialized;
        private bool _sourcesSubscribed;
        private Camera _camera;

        // ── Outgoing events (hosts: analytics, LMS hint/reset logging) ─────
        public event Action<int> StepSelected;
        public event Action<int> HintRequested;
        public event Action      ResetConfirmed;
        /// <summary>Raised instead of <see cref="ResetConfirmed"/> when <see cref="_training"/>'s retry gate refused.</summary>
        public event Action<RetryDecision> RetryBlocked;

        // ── Introspection (tests, host UI) ────────────────────────────────
        public IReadOnlyList<ProcedureStepViewModel> Steps => _steps;
        public int  FocusedStepIndex { get; private set; } = -1;
        public bool DetailsExpanded  => _detailsExpanded;
        public bool HintShown        => _hintShown;
        public float BoardWidthMetres => _boardWidthMetres;
        public ProcedureBoardView       View     => _view;
        public ProcedureTileList        TileList => _tileList;
        public ProcedureStepDetailView  Detail   => _detail;
        public ProcedureBoardActionBar  Actions  => _actions;
        public AssemblySessionManager   Session  => _session;
        public TrainingProgressionSystem Training => _training;

        // ── Lifecycle ─────────────────────────────────────────────────────

        private void Awake() => Initialize();

        private void OnEnable()
        {
            Initialize();
            SubscribeSources();
            Refresh();
        }

        private void OnDisable() => UnsubscribeSources();

        private void Start()
        {
            AcquireCamera();
            if (_stationAnchor != null) PlaceAtAnchor();
            _view.SetVisible(_startVisible, animate: false);
            WarnIfNoEventSystem();
            Refresh();   // the session may have begun after our OnEnable
        }

        private void OnDestroy()
        {
            UnsubscribeSources();
            if (!_initialized) return;
            _tileList.TileSelected         -= SelectProcedureStep;
            _detail.MoreDetailsPressed     -= OpenDetails;
            _actions.DetailsPressed        -= OpenDetails;
            _actions.HintPressed           -= RequestHint;
            _actions.ResetConfirmed        -= ConfirmReset;
            _actions.AcknowledgeRequested  -= AcknowledgeRemediation;
        }

        /// <summary>Builds the board from code when no views were assigned (idempotent).</summary>
        public void EnsureBuilt()
        {
            if (_view == null || _tileList == null || _detail == null || _actions == null)
            {
                ProcedureBoardBuilder.Build(this, _style, _strings);
                _initialized = false;   // new views need their listeners attached by Initialize()
            }
        }

        private void Initialize()
        {
            if (_initialized) return;

            if (_session == null) _session = FindAnyObjectByType<AssemblySessionManager>();
            if (_errors  == null) _errors  = FindAnyObjectByType<AssemblyErrorHandler>();
            if (_training == null) _training = FindAnyObjectByType<TrainingProgressionSystem>();

            EnsureBuilt();
            _view.ApplyStyle(_style);

            _tileList.TileSelected         += SelectProcedureStep;
            _detail.MoreDetailsPressed     += OpenDetails;
            _actions.DetailsPressed        += OpenDetails;
            _actions.HintPressed           += RequestHint;
            _actions.ResetConfirmed        += ConfirmReset;
            _actions.AcknowledgeRequested  += AcknowledgeRemediation;
            _initialized = true;
        }

        // ── Session subscriptions (idempotent: hide/show never duplicates) ─

        internal void SubscribeSources()
        {
            if (_sourcesSubscribed) return;
            _sourcesSubscribed = true;

            if (_session != null)
            {
                _session.OnStepAdvanced     += HandleStepAdvanced;
                _session.OnSessionCompleted += HandleSessionCompleted;
                _session.OnSessionReset     += HandleSessionReset;
            }
            if (_errors != null) _errors.OnErrorOccurred += HandleError;
        }

        internal void UnsubscribeSources()
        {
            if (!_sourcesSubscribed) return;
            _sourcesSubscribed = false;

            if (_session != null)
            {
                _session.OnStepAdvanced     -= HandleStepAdvanced;
                _session.OnSessionCompleted -= HandleSessionCompleted;
                _session.OnSessionReset     -= HandleSessionReset;
            }
            if (_errors != null) _errors.OnErrorOccurred -= HandleError;
        }

        private void HandleStepAdvanced(int completed, int next, bool complete)
        {
            ClearFocusState();
            Refresh();
        }

        private void HandleSessionCompleted() => Refresh();

        private void HandleSessionReset()
        {
            ClearFocusState();
            _actions.DisarmReset();
            // OnSessionReset fires BEFORE BeginSession resets the step cursor —
            // refresh one frame later so we read the fresh cursor (same as PartLabelSystem).
            if (isActiveAndEnabled) StartCoroutine(RefreshNextFrame());
        }

        private IEnumerator RefreshNextFrame()
        {
            yield return null;
            Refresh();
        }

        private void HandleError(AssemblyErrorHandler.ErrorRecord record)
        {
            if (_session == null) return;
            _errorStepIndex = _session.CurrentStepIndex;
            Refresh();
        }

        private void ClearFocusState()
        {
            _selectedIndex = -1;
            _detailsExpanded = false;
            _hintShown = false;
            _errorStepIndex = -1;
        }

        // ── Presentation ──────────────────────────────────────────────────

        /// <summary>Re-reads authoritative session state and re-renders.</summary>
        public void Refresh()
        {
            if (!_initialized) return;

            if (_session != null)
                Present(_session.Definition, _session.CurrentStepIndex, _session.IsComplete);
            else
                Present(_presentedDefinition, _presentedStep, _presentedComplete);   // host-driven mode
        }

        /// <summary>
        /// Renders the given state. Public so hosts and tests can present without
        /// a live session; the controller never writes state back.
        /// </summary>
        public void Present(AssemblyDefinition definition, int currentStep, bool complete)
        {
            Initialize();
            _presentedDefinition = definition; _presentedStep = currentStep; _presentedComplete = complete;
            var plan = _training != null ? _training.CurrentRemediationPlan : null;
            ProcedureBoardViewModelFactory.Build(definition, currentStep, complete, _errorStepIndex, _steps, plan);

            int total = _steps.Count;
            int activeRow = complete ? total - 1 : Mathf.Clamp(currentStep, 0, Mathf.Max(0, total - 1));
            FocusedStepIndex = total == 0 ? -1
                             : (_selectedIndex >= 0 && _selectedIndex < total) ? _selectedIndex
                                                                               : activeRow;

            string title = string.IsNullOrEmpty(_boardTitle) ? BoardStringTable.Resolve(_strings).boardTitle : _boardTitle;
            _view.SetHeader(title, Mathf.Min(currentStep + 1, total), total, complete && total > 0,
                            ProcedureBoardViewModelFactory.Progress(total, currentStep, complete));
            _tileList.Bind(_steps, _style, _selectedIndex, _strings);

            var focused = FocusedStepIndex >= 0 ? _steps[FocusedStepIndex] : null;
            _detail.Bind(focused, _style, _detailsExpanded, _hintShown, _strings);

            bool retryBlocked = _training != null && _training.CurrentRetryDecision == RetryDecision.Exhausted;
            bool retryNeedsAck = _training != null && !retryBlocked && _training.CurrentRetryDecision == RetryDecision.RequiresRemediationFirst && !_training.CanRetry;
            _actions.Refresh(_style, _detailsExpanded && HasDetail(focused),
                             focused != null && !string.IsNullOrWhiteSpace(focused.Hint), _hintShown, _strings,
                             retryBlocked, retryNeedsAck);
        }

        private static bool HasDetail(ProcedureStepViewModel vm) =>
            vm != null && !string.IsNullOrWhiteSpace(vm.Detail);

        // ── Commands (view focus only; none mutate the session) ───────────

        /// <summary>Focuses a tile's details. Does NOT change the session's current step.</summary>
        public void SelectProcedureStep(int index)
        {
            if (index < 0 || index >= _steps.Count) return;
            _selectedIndex = index;
            _hintShown = false;
            _detailsExpanded = false;
            Refresh();
            StepSelected?.Invoke(index);
        }

        /// <summary>Toggles the expanded "more details" section for the focused step.</summary>
        public void OpenDetails()
        {
            _detailsExpanded = !_detailsExpanded;
            Refresh();
        }

        /// <summary>Reveals/hides the focused step's hint. Never affects completion.</summary>
        public void RequestHint()
        {
            var vm = FocusedStepIndex >= 0 ? _steps[FocusedStepIndex] : null;
            if (vm == null || string.IsNullOrWhiteSpace(vm.Hint)) return;

            _hintShown = !_hintShown;
            Refresh();
            if (_hintShown) HintRequested?.Invoke(vm.Index);
        }

        /// <summary>Arms the RESET confirmation, exactly as pressing the button does.</summary>
        public void RequestReset() => _actions.PressReset();

        /// <summary>
        /// The only command that reaches the domain: asks for a new attempt. Goes through
        /// <see cref="TrainingProgressionSystem.TryRetry"/> when <see cref="_training"/> is present — gated by the
        /// last failed attempt's remediation plan (PRD FR 3/6.5) — and raises <see cref="RetryBlocked"/> instead of
        /// resetting when refused. Falls back to an unconditional <c>AssemblySessionManager.ResetSession</c> when
        /// there is no training component to gate against (unchanged behaviour from before the gate existed).
        /// </summary>
        public void ConfirmReset()
        {
            if (_training != null)
            {
                if (!_training.TryRetry()) { RetryBlocked?.Invoke(_training.CurrentRetryDecision); Refresh(); return; }
            }
            else if (_session != null) _session.ResetSession();
            ResetConfirmed?.Invoke();
        }

        /// <summary>Clears the remediation-required block so the next RESET press behaves normally.</summary>
        public void AcknowledgeRemediation()
        {
            _training?.AcknowledgeRemediation();
            Refresh();
        }

#if UNITY_EDITOR
        // ── Editor design-time preview (stripped from player builds) ──────

        /// <summary>Renders sample steps (matching the concept image) so the board can be styled without a session.</summary>
        public void PreviewSample()
        {
            EnsureBuilt();
            var def = ScriptableObject.CreateInstance<AssemblyDefinition>();
            def.hideFlags = HideFlags.HideAndDontSave;
            def.mode = AssemblyMode.Ordered;
            def.steps = new List<AssemblyStepData>
            {
                new AssemblyStepData { title = "Verify orientation", instruction = "Check part alignment and keying features." },
                new AssemblyStepData
                {
                    title = "Install cover plate",
                    instruction = "Place and align the cover plate on the housing, ensuring proper orientation with locating pins.",
                    safetyNote = "Ensure equipment is powered down before installing the cover plate.",
                    requiredTools = new List<string> { "Hex Driver (5 mm)", "Torque Wrench (0-10 Nm)" },
                    detail = "Seat the plate on both locating pins before starting any fastener.",
                    hint = "Align the two locating pins with the holes first."
                },
                new AssemblyStepData { title = "Secure fasteners", instruction = "Install and tighten to specification." },
                new AssemblyStepData { title = "Complete final check", instruction = "Verify assembly and clear tools." },
                new AssemblyStepData { title = "System test (future)", instruction = "Run system test after assembly." }
            };
            for (int i = 0; i < def.steps.Count; i++) def.steps[i].stepIndex = i;

            Present(def, 1, false);
        }

        /// <summary>Removes preview tiles so nothing generated is left in the scene.</summary>
        public void ClearPreview()
        {
            if (_tileList == null) return;
            _tileList.ClearTiles();
            Present(null, 0, false);
        }
#endif

        // ── Visibility / placement ────────────────────────────────────────

        public void Show()   => _view.Show();
        public void Hide()   => _view.Hide();
        public void Toggle() => _view.Toggle();
        public void SetCollapsed(bool collapsed) => _view.SetCollapsed(collapsed);

        /// <summary>Places the board in front of the learner once (not a per-frame head lock).</summary>
        public void Recenter()
        {
            AcquireCamera();
            if (_camera == null) return;

            Vector3 fwd = _camera.transform.forward; fwd.y = 0f;
            fwd = fwd.sqrMagnitude > 0.001f ? fwd.normalized : Vector3.forward;

            Vector3 pos = _camera.transform.position + fwd * _recenterDistance;
            pos.y = _camera.transform.position.y + _recenterHeightOffset;
            transform.SetPositionAndRotation(pos, Quaternion.LookRotation(fwd, Vector3.up));
        }

        private void PlaceAtAnchor()
        {
            Vector3 pos = _stationAnchor.position;
            Quaternion rot = _stationAnchor.rotation;
            if (_camera != null)
            {
                // Face the learner with a single upright yaw; canvas +Z points away from the viewer.
                Vector3 away = pos - _camera.transform.position; away.y = 0f;
                if (away.sqrMagnitude > 0.001f) rot = Quaternion.LookRotation(away.normalized, Vector3.up);
            }
            transform.SetPositionAndRotation(pos, rot);
        }

        private void AcquireCamera()
        {
            if (_camera == null || !_camera.isActiveAndEnabled) _camera = Camera.main;
            if (_camera == null && Camera.allCameras.Length > 0) _camera = Camera.allCameras[0];
            if (_camera != null && _view != null && _view.Canvas != null) _view.Canvas.worldCamera = _camera;
        }

        private void WarnIfNoEventSystem()
        {
            if (EventSystem.current == null && FindAnyObjectByType<EventSystem>() == null)
                SDKLog.Warn("[VRAssemblySDK] ProcedureBoardController: no EventSystem in the scene — " +
                            "ray/poke interaction with the board needs an EventSystem with an XRUIInputModule " +
                            "(XR Interaction Toolkit 'UI Setup').", this);
        }
    }
}
