using System;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using VRAssemblySDK.Events;
using VRAssemblySDK.Interfaces;
using VRAssemblySDK.StateMachine;

namespace VRAssemblySDK.Core
{
    /// <summary>
    /// Attach to each assembly part root. Drives the shared state machine from
    /// an <see cref="Interaction.Backend.IPartInteractor"/> backend — XRI by
    /// default (auto-added when an XRGrabInteractable is present), or a Meta
    /// backend if one is attached. This class references no concrete toolkit.
    ///
    /// For the default XRI backend, configure the XRGrabInteractable interaction
    /// layer (e.g. Step1) in the Inspector to match the socket's layer — same as
    /// any standard XRI setup.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class AssemblablePart : MonoBehaviour, IAssemblable
    {
        // ── Static broadcast ──────────────────────────────────────────────
        public static event Action<AssemblablePart, AssemblyPartState, AssemblyPartState>
            OnAnyStateChanged;

        // ── Inspector ─────────────────────────────────────────────────────

        [Header("Data")]
        [SerializeField] private AssemblyPartData _partData;

        [Header("Event Channel (optional)")]
        [SerializeField] private PartStateChangedEventChannel _stateChangedChannel;

        [Header("Session Manager (optional, auto-found if null — only used by releasePolicy = ToTray)")]
        [SerializeField] private AssemblySessionManager _sessionManager;

        // ── IAssemblable ──────────────────────────────────────────────────

        public string           PartID      => _partData != null ? _partData.partID      : name;
        public string           PartName    => _partData != null ? _partData.displayName : name;
        public AssemblyPartData PartData    => _partData;
        // State accessors are null-safe: editor tooling (AssemblyGraphDebugWindow)
        // and other edit-mode callers may read these before Awake creates the
        // state machine. Treat "not yet initialised" as Idle.
        public bool             IsAssembled => _stateMachine != null &&
                                               _stateMachine.CurrentState >= AssemblyPartState.Snapped;
        public bool             IsLocked    => _stateMachine != null &&
                                              (_stateMachine.CurrentState == AssemblyPartState.Locked
                                            || _stateMachine.CurrentState == AssemblyPartState.Completed);

        public AssemblyPartState CurrentState =>
            _stateMachine != null ? _stateMachine.CurrentState : AssemblyPartState.Idle;

        /// <summary>The socket this part was last snapped into (install socket or tray slot), or null.</summary>
        public ISocket CurrentSocket => _pendingSocket;

        /// <summary>
        /// The grab gate. Anything gating grab from outside the part — sequencing, prerequisites — writes here, and
        /// any frontend deciding whether it may pick the part up reads here, never a concrete toolkit component, so
        /// it works the same on every backend. With no backend there is no gate: reads true, writes are ignored
        /// (a desktop-only part has nothing to gate it).
        /// </summary>
        public bool GrabEnabled
        {
            get => _interactor == null || _interactor.GrabEnabled;
            set { if (_interactor != null) _interactor.GrabEnabled = value; }
        }

        // ── Internal ──────────────────────────────────────────────────────

        private AssemblyPartStateMachine _stateMachine;
        private Interaction.Backend.IPartInteractor _interactor;
        private Rigidbody                _rb;
        private ISocket                  _pendingSocket;

        // Authored gravity setting, captured at Awake and restored on unlock —
        // never assume 'true'; assembly parts are typically authored gravity-off.
        private bool _initialUseGravity;
        private bool _initialKinematic;
        private int  _resetGeneration;   // invalidates a pending post-reset physics restore

        // Local pose relative to the socket's SnapTransform, captured at lock
        // time and re-asserted whenever anything moves the part (see LateUpdate).
        private Vector3    _lockedLocalPos;
        private Quaternion _lockedLocalRot;
        private bool       _lockPoseCaptured;

        // Rest pose for a part PARKED on a tray/table slot. Such a part is deliberately not locked
        // (it must stay grabbable), so nothing held it to the slot: XRI's residual movement or a nudge left it
        // at whatever orientation the player released it in. Held like a locked part, until picked up.
        private Vector3    _restLocalPos;
        private Quaternion _restLocalRot;
        private bool       _restPoseCaptured;

        // Authored starting parent/pose, captured at Awake and restored by
        // ResetPart() — session reset must return parts to where they began,
        // not merely to wherever they were unparented to (see Scenario E,
        // PHASE1_VALIDATION_SLICE.md: "All parts return to their authored
        // starting pose and state").
        private Transform  _initialParent;
        private Vector3    _initialLocalPos;
        private Quaternion _initialLocalRot;
        private Vector3    _initialLocalScale;

        // World-space fallback for when the authored parent no longer exists, plus the
        // visibility the part started with. A reset that restores only position would
        // leave a part that was hidden, deactivated or rescaled during the attempt
        // looking like it "disappeared".
        private bool       _hadParent;
        private Vector3    _initialWorldPos;
        private Quaternion _initialWorldRot;
        private Vector3    _initialLossyScale;
        private bool       _initialActive;
        private Renderer[] _renderers = System.Array.Empty<Renderer>();
        private bool[]     _renderersInitiallyEnabled = System.Array.Empty<bool>();

        // ── Lifecycle ─────────────────────────────────────────────────────

        private void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _initialUseGravity = _rb.useGravity;
            _initialKinematic  = _rb.isKinematic;

            _initialParent   = transform.parent;
            _initialLocalPos = transform.localPosition;
            _initialLocalRot = transform.localRotation;
            _initialLocalScale = transform.localScale;
            _hadParent         = transform.parent != null;
            _initialWorldPos   = transform.position;
            _initialWorldRot   = transform.rotation;
            _initialLossyScale = transform.lossyScale;
            _initialActive     = gameObject.activeSelf;

            _renderers = GetComponentsInChildren<Renderer>(includeInactive: true);
            _renderersInitiallyEnabled = new bool[_renderers.Length];
            for (int i = 0; i < _renderers.Length; i++)
                _renderersInitiallyEnabled[i] = _renderers[i] != null && _renderers[i].enabled;

            // Resolve the interaction backend through the seam. A Meta backend
            // component (if the project added one) is used as-is; otherwise the
            // XRI backend is auto-added when an XRGrabInteractable is present.
            // AssemblablePart itself no longer references any concrete toolkit.
            _interactor = GetComponent<Interaction.Backend.IPartInteractor>();

            // Another backend (e.g. Meta hands) owns grabbing: an XRGrabInteractable left from an XRI setup must not
            // stay live beside it, or an XRI socket would see the part as unheld and pull it out of the hand.
            // Runtime-only, same reasoning as AssemblySocket: the asset keeps it as the non-Meta-build fallback.
            if (_interactor != null && !(_interactor is Interaction.Backend.XRIPartBackend))
            {
                var xrGrab = GetComponent<XRGrabInteractable>();
                if (xrGrab != null) xrGrab.enabled = false;
            }

            if (_interactor == null)
            {
                if (GetComponent<XRGrabInteractable>() != null)
                    _interactor = gameObject.AddComponent<Interaction.Backend.XRIPartBackend>();
                else
                    SDKLog.Warn($"[VRAssemblySDK] AssemblablePart '{PartID}' has no interaction " +
                                "backend (no IPartInteractor and no XRGrabInteractable). Add ISDKPartBackend " +
                                "for Meta hand interaction. Grab/snap input will not work.", this);
            }

            bool log = VRAssemblySDKSettings.Instance != null
                    && VRAssemblySDKSettings.Instance.logStateTransitions;

            _stateMachine = new AssemblyPartStateMachine(PartID, log);
            _stateMachine.OnStateChanged += HandleStateChanged;

            if (_interactor != null)
            {
                _interactor.Grabbed      += OnPartGrabbed;
                _interactor.Released     += OnPartReleased;
                _interactor.HoverEntered += OnBackendHoverEntered;
                _interactor.HoverExited  += OnBackendHoverExited;
            }
        }

        private void OnBackendHoverEntered()
        {
            // Hovered is a pre-grab affordance state. While the part is
            // Grabbed/HoveringSocket/etc., other interactors (notably the SOCKET
            // hovering the carried part) still fire hover — that's not a state
            // change, and transitioning would spam "Invalid transition" warnings.
            if (_stateMachine.CurrentState == AssemblyPartState.Idle)
                _stateMachine.TryTransition(AssemblyPartState.Hovered);
        }

        private void OnBackendHoverExited()
        {
            if (_stateMachine.CurrentState == AssemblyPartState.Hovered)
                _stateMachine.TryTransition(AssemblyPartState.Idle);
        }

        private void OnDestroy()
        {
            _stateMachine.OnStateChanged -= HandleStateChanged;

            if (_interactor != null)
            {
                _interactor.Grabbed      -= OnPartGrabbed;
                _interactor.Released     -= OnPartReleased;
                _interactor.HoverEntered -= OnBackendHoverEntered;
                _interactor.HoverExited  -= OnBackendHoverExited;
            }
        }

        // ── IAssemblable implementation ───────────────────────────────────

        public void OnPartGrabbed()
        {
            _restPoseCaptured = false;   // picked up off the tray — the hand owns the pose now
            if (IsLocked) return;

            // If this part is currently SEATED in a socket (state == Snapped,
            // armed for removal) and the player grabs it directly, the socket's
            // XRSocketInteractor never selected it — we seated it silently — so
            // no socket select-exit fires. Tell the socket to release now, which
            // runs ReleasePart → NotifyPartRemoved → step advance. Without this,
            // pulling out a removable part never advances the maintenance step.
            if (_stateMachine.CurrentState == AssemblyPartState.Snapped &&
                _pendingSocket != null && _pendingSocket.IsOccupied)
            {
                var socket = _pendingSocket;
                _pendingSocket = null;

                // Release from the socket WITHOUT restoring resting dynamics —
                // the grabber (XRI / desktop controller) owns the Rigidbody now.
                // This still fires NotifyPartRemoved → step advance.
                socket.ReleasePart(beingGrabbed: true);

                // Re-enable pose freedom that lock had taken.
                _lockPoseCaptured = false;
                _interactor.GrabEnabled = true;
            }

            _stateMachine.TryTransition(AssemblyPartState.Grabbed);
        }

        public void OnPartReleased()
        {
            if (IsLocked) return;
            if (_stateMachine.CurrentState == AssemblyPartState.HoveringSocket) return;   // a socket is about to catch it

            _stateMachine.TryTransition(AssemblyPartState.Idle);

            // Defer: a hand release that's within a socket's hover range transitions through Idle for one frame
            // before the socket's own auto-select catches it (see the state machine's transition table). Only a
            // part that is STILL Idle after that settles is genuinely a free drop in open space.
            if (_partData != null && _partData.releasePolicy != PlacementPolicy.Stay && isActiveAndEnabled)
                StartCoroutine(ApplyReleasePolicyIfStillIdle());
        }

        private System.Collections.IEnumerator ApplyReleasePolicyIfStillIdle()
        {
            yield return new WaitForEndOfFrame();
            if (_stateMachine.CurrentState != AssemblyPartState.Idle) yield break;
            ApplyReleasePolicy();
        }

        /// <summary>What releasePolicy actually does, split out from the frame-deferral coroutine above so it is
        /// directly testable (no WaitForEndOfFrame timing to drive in an edit-mode test).</summary>
        private void ApplyReleasePolicy()
        {
            switch (_partData.releasePolicy)
            {
                case PlacementPolicy.Fall:
                    if (_rb != null) _rb.useGravity = true;
                    break;

                case PlacementPolicy.ReturnToStart:
                    ResetPart();
                    break;

                case PlacementPolicy.ToTray:
                    if (_sessionManager == null) _sessionManager = FindAnyObjectByType<AssemblySessionManager>();
                    if (_sessionManager != null && _sessionManager.TryGetStagingSocketForPart(PartID, out var tray) && !tray.IsOccupied)
                        tray.SeatSilently(this);
                    else
                        SDKLog.Warn($"[VRAssemblySDK] Part '{PartID}': releasePolicy is ToTray but no free tray/table slot is defined for it.", this);
                    break;
            }
        }

        public void OnPartSnapped(ISocket socket)
        {
            _pendingSocket = socket;
            _stateMachine.TryTransition(AssemblyPartState.Snapping);
            _stateMachine.TryTransition(AssemblyPartState.Snapped);

            _rb.isKinematic = true;
            _rb.useGravity  = false;   // full lock — kinematic alone leaves gravity flag dirty in Inspector
            // Tray/table (staging) slots park a removed part: it stays grabbable so it can
            // be picked up again, whatever the part's lockOnSnap says.
            bool lockIt = _partData != null && _partData.lockOnSnap && !socket.IsStaging;
            _interactor.GrabEnabled = !lockIt;

            if (lockIt)
                OnPartLocked();

            if (socket.IsStaging) CaptureRestPose();
        }

        public void OnPartLocked()
        {
            _stateMachine.TryTransition(AssemblyPartState.Locked);
            _interactor.GrabEnabled = false;

            // Capture the pose relative to our parent (the socket's SnapTransform —
            // parenting happens in FinalizeSnap before this is called). LateUpdate
            // re-asserts it against ANY external write: scene-view mouse drags in
            // Play mode, stray physics, animation, or scripts.
            if (transform.parent != null)
            {
                _lockedLocalPos   = transform.localPosition;
                _lockedLocalRot   = transform.localRotation;
                _lockPoseCaptured = true;
                transform.hasChanged = false;
            }
        }

        private void CaptureRestPose()
        {
            if (transform.parent == null) return;   // parked parts are parented under the slot's SnapTransform
            _restLocalPos     = transform.localPosition;
            _restLocalRot     = transform.localRotation;
            _restPoseCaptured = true;
            transform.hasChanged = false;
        }

        /// <summary>True while the part is being held to a tray/table slot's resting pose.</summary>
        public bool IsHeldAtRestPose => _restPoseCaptured;

        public void OnPartUnlocked()
        {
            _lockPoseCaptured = false;
            _restPoseCaptured = false;

            _stateMachine.TryTransition(AssemblyPartState.Idle);
            _rb.isKinematic = false;
            _rb.useGravity  = _initialUseGravity; // authored value, not hardcoded 'true'
            _interactor.GrabEnabled = true;
        }

        /// <summary>See IAssemblable.ForceReleaseGrab. No-op if there is no backend or nothing is holding the part.</summary>
        public void ForceReleaseGrab() => _interactor?.ForceRelease();

        /// <summary>
        /// Arms a LOCKED, seated part for removal (maintenance procedures): the
        /// state drops to Snapped (so the socket's locked-occupant guard permits
        /// release) and the grab is re-enabled — but the part STAYS kinematic and
        /// parented in its socket until the trainee actually pulls it out, at
        /// which point the normal socket-release path restores its dynamics.
        /// </summary>
        public void UnlockForRemoval()
        {
            if (!IsLocked) return;

            _lockPoseCaptured = false;   // stop pose enforcement — it may leave now
            _stateMachine.TryTransition(AssemblyPartState.Snapped);
            _interactor.GrabEnabled = true;
        }

        /// <summary>
        /// Restores this part to its authored starting parent, local pose, and
        /// Idle state. Called by <see cref="AssemblySessionManager.ResetSession"/>
        /// for every part in the scene so a fresh attempt starts from a known,
        /// deterministic configuration rather than wherever the previous attempt
        /// left the part physically.
        /// </summary>
        public void ResetPart()
        {
            _resetGeneration++;
            _pendingSocket    = null;
            _lockPoseCaptured = false;
            _restPoseCaptured = false;

            // 1. Nothing may still be holding the part — a hand, or a socket's XRI
            //    selection — or it keeps being dragged while we try to return it.
            if (_interactor != null)
            {
                _interactor.ForceRelease();
                _interactor.GrabEnabled = true;
            }

            // 2. Freeze while restoring. Assembled start poses have tightly fitting
            //    colliders; releasing them to physics in the same frame lets
            //    depenetration and leftover velocity throw parts apart.
            if (_rb != null)
            {
                if (!_rb.isKinematic)
                {
                    _rb.linearVelocity  = Vector3.zero;   // must precede isKinematic (Unity 6 warns otherwise)
                    _rb.angularVelocity = Vector3.zero;
                }
                _rb.isKinematic = true;
                _rb.useGravity  = false;
            }

            // 3. Visibility. A part hidden or deactivated during the attempt must come
            //    back exactly as it started, or the reset looks like it "lost" the part.
            if (gameObject.activeSelf != _initialActive) gameObject.SetActive(_initialActive);
            for (int i = 0; i < _renderers.Length; i++)
                if (_renderers[i] != null) _renderers[i].enabled = _renderersInitiallyEnabled[i];

            // 4. Transform: parent, pose AND SCALE. Snapping re-parents with
            //    worldPositionStays, which rewrites localScale relative to the socket; putting the
            //    part back under a scaled CAD root with that leftover value shrinks/grows it by the
            //    root's scale — the part is still there, but effectively invisible.
            if (_hadParent && _initialParent == null)
            {
                // The authored parent was destroyed during the attempt: fall back to the world pose.
                transform.SetParent(null, worldPositionStays: false);
                transform.SetPositionAndRotation(_initialWorldPos, _initialWorldRot);
                transform.localScale = _initialLossyScale;   // no parent now: local scale == world scale
                SDKLog.Warn($"[VRAssemblySDK] Part '{PartID}': its authored parent no longer exists; " +
                            "reset placed it at its starting WORLD position instead.", this);
            }
            else
            {
                transform.SetParent(_initialParent, worldPositionStays: false);
                transform.SetLocalPositionAndRotation(_initialLocalPos, _initialLocalRot);
            }
            if (!(_hadParent && _initialParent == null))
                transform.localScale = _initialLocalScale;
            transform.hasChanged = false;

            _stateMachine?.ForceReset();

            // 5. Give physics back a couple of steps later, and only if nothing has
            //    claimed the part meanwhile (session PreAssembleAll seats+locks it in
            //    this same frame, leaving it non-Idle — that lock must be left alone).
            if (Application.isPlaying && isActiveAndEnabled) StartCoroutine(RestorePhysicsAfterReset(_resetGeneration));
            else                                            RestorePhysics();
        }

        /// <summary>Snapshot used by the reset audit to explain why a part did not come back.</summary>
        public struct ResetInfo
        {
            public string PartID;
            public float  DistanceFromStart;   // metres from the authored start position
            public float  ScaleError;          // largest relative difference between current and start WORLD scale (0 = identical, 1 = 100%)
            public bool   ActiveSelf, ShouldBeActive;
            public int    RenderersDisabled;   // renderers off that started on
            public bool   ParentLost;          // authored parent destroyed
            public bool   HasJoint;            // a Joint on the part can drag it back after reset
            public AssemblyPartState State;
        }

        private static float RelDiff(float now, float start) =>
            Mathf.Abs(now - start) / Mathf.Max(Mathf.Abs(start), 1e-6f);

        public ResetInfo GetResetInfo()
        {
            // WORLD size vs start, as a fraction. Comparing LOCAL scale was wrong: a part seated under a socket
            // legitimately has a different local scale than under its start parent while looking identical.
            var s = transform.lossyScale;
            int off = 0;
            for (int i = 0; i < _renderers.Length; i++)
                if (_renderers[i] != null && _renderersInitiallyEnabled[i] && !_renderers[i].enabled) off++;

            return new ResetInfo
            {
                PartID            = PartID,
                DistanceFromStart = DistanceFromInitialPose(),
                ScaleError        = Mathf.Max(RelDiff(s.x, _initialLossyScale.x),
                                    Mathf.Max(RelDiff(s.y, _initialLossyScale.y),
                                              RelDiff(s.z, _initialLossyScale.z))),
                ActiveSelf        = gameObject.activeSelf,
                ShouldBeActive    = _initialActive,
                RenderersDisabled = off,
                ParentLost        = _hadParent && _initialParent == null,
                HasJoint          = GetComponent<Joint>() != null,
                State             = CurrentState
            };
        }

        private System.Collections.IEnumerator RestorePhysicsAfterReset(int generation)
        {
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            if (generation != _resetGeneration) yield break;
            if (_stateMachine.CurrentState != AssemblyPartState.Idle) yield break;
            RestorePhysics();
        }

        private void RestorePhysics()
        {
            if (_rb == null) return;
            _rb.isKinematic = _initialKinematic;
            _rb.useGravity  = _initialUseGravity;
        }

        /// <summary>
        /// Distance (metres) between where this part is now and where a reset should
        /// have put it (its authored parent-local start pose). Lets the session verify
        /// a reset instead of leaving parts silently displaced.
        /// </summary>
        public float DistanceFromInitialPose()
        {
            Vector3 expected = _initialParent != null            ? _initialParent.TransformPoint(_initialLocalPos)
                             : _hadParent                        ? _initialWorldPos    // authored parent destroyed
                                                                 : _initialLocalPos;   // was a scene root: local == world
            return Vector3.Distance(transform.position, expected);
        }

        /// <summary>
        /// Marks this part Completed once the owning session confirms the whole
        /// assembly is done (see <see cref="AssemblySessionManager"/>). No-op
        /// unless the part is currently Locked — the state machine only defines
        /// a Locked → Completed edge, so a snapped-but-unlocked part (lockOnSnap
        /// = false) intentionally stays at Snapped rather than being forced
        /// through an undefined transition.
        /// </summary>
        public void MarkCompleted()
        {
            if (_stateMachine != null && _stateMachine.CurrentState == AssemblyPartState.Locked)
                _stateMachine.TryTransition(AssemblyPartState.Completed);
        }

        // ── Locked-pose enforcement ───────────────────────────────────────
        // Polling justification: there is NO event for external transform writes
        // (scene-view drags don't raise callbacks), so transform.hasChanged is the
        // only reliable detection. Cost is one bool read per frame, and the reset
        // branch only runs when something actually moved a locked part.
        private void LateUpdate()
        {
            if (_restPoseCaptured)
            {
                if (_interactor != null && _interactor.IsGrabbed) _restPoseCaptured = false;   // picked up
                else if (transform.hasChanged)
                {
                    transform.SetLocalPositionAndRotation(_restLocalPos, _restLocalRot);
                    transform.hasChanged = false;
                }
            }

            if (!_lockPoseCaptured || !IsLocked) return;
            if (!transform.hasChanged) return;

            transform.SetLocalPositionAndRotation(_lockedLocalPos, _lockedLocalRot);
            transform.hasChanged = false;
        }

        // ── Socket hover notifications (called by AssemblySocket) ─────────

        /// <summary>
        /// Pointer-hover notifications for NON-XR frontends (desktop mouse,
        /// touch). Mirrors the XRI hoverEntered/hoverExited listeners exactly, so
        /// HighlightSystem and other state consumers behave identically whether
        /// the hover came from a VR ray or a mouse cursor.
        /// </summary>
        public void NotifyPointerHoverEnter()
        {
            if (_stateMachine.CurrentState == AssemblyPartState.Idle)
                _stateMachine.TryTransition(AssemblyPartState.Hovered);
        }

        public void NotifyPointerHoverExit()
        {
            if (_stateMachine.CurrentState == AssemblyPartState.Hovered)
                _stateMachine.TryTransition(AssemblyPartState.Idle);
        }

        public void NotifyEnterSocketRange(ISocket socket)
        {
            if (_stateMachine.CurrentState == AssemblyPartState.Grabbed)
            {
                _pendingSocket = socket;
                _stateMachine.TryTransition(AssemblyPartState.HoveringSocket);
            }
        }

        public void NotifyExitSocketRange(ISocket socket)
        {
            if (_stateMachine.CurrentState == AssemblyPartState.HoveringSocket
                && _pendingSocket == socket)
            {
                _pendingSocket = null;
                _stateMachine.TryTransition(AssemblyPartState.Grabbed);
            }
        }

        // ── State forwarding ──────────────────────────────────────────────

        private void HandleStateChanged(AssemblyPartState prev, AssemblyPartState next)
        {
            _stateChangedChannel?.Raise(new PartStateChangedPayload
            {
                PartID        = PartID,
                PreviousState = prev,
                NewState      = next
            });
            OnAnyStateChanged?.Invoke(this, prev, next);
        }
    }
}
