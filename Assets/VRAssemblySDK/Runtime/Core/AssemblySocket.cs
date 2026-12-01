using System.Collections;
using UnityEngine;
using VRAssemblySDK.Interaction.Backend;
using VRAssemblySDK.Interfaces;
using VRAssemblySDK.Snap;

namespace VRAssemblySDK.Core
{
    /// <summary>
    /// Handles SDK-level snap logic: validator pipeline, session tracking, state machine notification, part
    /// parenting, and safe release. Talks ONLY to <see cref="ISocketBackend"/> — never to a concrete interaction
    /// toolkit (UNIVERSALITY_EVALUATION.md #5: "keep XRI types out of Core"); configure the XRI-specific bits
    /// (interaction layer mask, attach transform, etc) on the auto-added <see cref="XRISocketBackend"/>/its
    /// XRSocketInteractor, same as always. A desktop or other backend plugs in with no changes here — same
    /// convention as <see cref="AssemblablePart"/>/<c>IPartInteractor</c> — but [RequireComponent] below still
    /// guarantees an XRSocketInteractor exists on every socket for backward compatibility with existing content
    /// and test fixtures that rely on it. When a non-XRI backend (Meta hands) drives the socket, Awake DISABLES
    /// that XRSocketInteractor so it cannot compete for the part; it stays in the asset as the fallback for builds
    /// without that backend.
    ///
    /// ── Snap validation ──────────────────────────────────────────────────────
    /// At Awake, <see cref="CanAccept"/> + <see cref="RunValidators"/> are installed into the backend via
    /// <c>SetAcceptancePredicate</c> — the backend guarantees every snap path it offers (hover-auto-select,
    /// ForceSelect, programmatic, …) runs this before committing.
    ///
    /// Add any number of <see cref="SnapValidator"/> components on this same
    /// GameObject; all active ones must pass for a snap to commit.
    ///
    /// Built-in validators:
    ///   PartIDValidator       — allowlist of accepted Part IDs
    ///   PartTagValidator      — accepts parts with a specific Unity tag
    ///   AssemblyStepValidator — gates the socket until a minimum step is reached
    /// </summary>
    [RequireComponent(typeof(UnityEngine.XR.Interaction.Toolkit.Interactors.XRSocketInteractor))]
    public class AssemblySocket : MonoBehaviour, ISocket
    {
        // ── Inspector ──────────────────────────────────────────────────────

        [Header("Data")]
        [SerializeField] private AssemblySocketData _socketData;

        [Header("Snap Target")]
        [SerializeField] private Transform _snapTransform;

        [Header("Session Manager (auto-found if null)")]
        [SerializeField] private AssemblySessionManager _sessionManager;

        // ── ISocket ────────────────────────────────────────────────────────

        public string    SocketID      => _socketData != null ? _socketData.socketID      : name;
        public string    AcceptsPartID => _socketData != null ? _socketData.acceptsPartID : string.Empty;
        public bool      IsOccupied    => _occupant != null;
        public bool      IsEnabled     => _backend != null && _backend.SocketEnabled;
        public Transform SnapTransform => _snapTransform != null ? _snapTransform : transform;
        public IAssemblable Occupant   => _occupant;

        /// <summary>Tray/table slot: parks a REMOVED part; never locks it and never counts as its install position.</summary>
        public bool IsStaging => _socketData != null && _socketData.role == SocketRole.Staging;

        public AssemblySocketData SocketData => _socketData;

        // ── Internal ───────────────────────────────────────────────────────

        private IAssemblable   _occupant;
        private bool           _finalizingSnap;
        private ISocketBackend _backend;
        private bool            _isQuitting;
        private bool            _warnedScale;

        /// <summary>All SnapValidator components found on this GameObject at Awake.</summary>
        private SnapValidator[] _validators = System.Array.Empty<SnapValidator>();

        // ── Lifecycle ──────────────────────────────────────────────────────

        private void Awake()
        {
            // Sockets are frequently reparented by users (e.g. moved onto an empty
            // "assembly stations" GameObject to stage the build elsewhere). Their
            // trigger and attach children are authored in world metres, which is
            // only valid at world scale (1,1,1) — re-assert it for whatever parent
            // we woke up under. Also re-applied on reparenting, see
            // OnTransformParentChanged.
            NormalizeWorldScale();

            // Cache validators once up-front (avoids per-frame allocation).
            // Components added after Awake won't be picked up — this is intentional
            // and matches VR-Builder's identical pattern in SnapZone.Awake().
            _validators = GetComponents<SnapValidator>();

            // Resolve the interaction backend through the seam. A desktop or other backend component (if the
            // project added one) is used as-is; otherwise the XRI backend is auto-added when an
            // XRSocketInteractor is present. AssemblySocket itself no longer references any concrete toolkit.
            _backend = GetComponent<ISocketBackend>();
            if (_backend == null)
            {
                if (GetComponent<UnityEngine.XR.Interaction.Toolkit.Interactors.XRSocketInteractor>() != null)
                    _backend = gameObject.AddComponent<XRISocketBackend>();
                else
                    SDKLog.Warn($"[VRAssemblySDK] Socket '{SocketID}' has no interaction backend " +
                                "(no ISocketBackend and no XRSocketInteractor). Add ISDKSocketBackend for Meta " +
                                "hand interaction. Snapping will not work.", this);
            }

            // Another backend (e.g. Meta hands) drives this socket: the XRSocketInteractor that [RequireComponent]
            // guarantees — fully configured, with its tag filter, on a socket converted from XRI — must not run
            // alongside it. XRI cannot see a Meta hand holding a part, treats the part as free, and would grab it
            // straight out of the hand. Disabled at runtime only: the asset keeps it, so a build without that
            // backend still falls back to XRI.
            if (_backend != null && !(_backend is XRISocketBackend))
            {
                var xr = GetComponent<UnityEngine.XR.Interaction.Toolkit.Interactors.XRSocketInteractor>();
                if (xr != null) xr.enabled = false;
            }

            if (_backend != null)
            {
                // Attach point: PREFER the pipeline's "XRIAttach" child — it sits at the part's AttachPoint pose
                // so the hover ghost and ease-in land exactly on the authored pose. Assigning _snapTransform here
                // (the old code) silently overwrote the editor wiring every play session and offset the ghost by
                // (pivot − mesh centre). SnapTransform remains the pose authority for AcceptPart; this is only the
                // backend's attach-point fallback for manually built sockets that lack an XRIAttach child.
                Transform attachChild = transform.Find("XRIAttach");
                _backend.AttachTransform = attachChild != null ? attachChild : _snapTransform;

                // The backend guarantees every snap path it offers runs this before committing — the
                // SDK-level rules (occupied/enabled/legacy acceptsPartID) plus every active SnapValidator.
                _backend.SetAcceptancePredicate(candidate =>
                {
                    var part = candidate != null ? candidate.GetComponent<AssemblablePart>() : null;
                    return part != null && CanAccept(part) && RunValidators(candidate.gameObject);
                });

                _backend.PartEntered      += OnBackendPartEntered;
                _backend.PartExited       += OnBackendPartExited;
                _backend.PartHoverEntered += OnBackendPartHoverEntered;
                _backend.PartHoverExited  += OnBackendPartHoverExited;
            }

            if (_sessionManager == null)
                _sessionManager = FindAnyObjectByType<AssemblySessionManager>();

            if (_sessionManager == null)
                SDKLog.Warn($"[VRAssemblySDK] Socket '{SocketID}' has no AssemblySessionManager " +
                            "in the scene; it will accept/release parts standalone with no " +
                            "session/step tracking. Add an AssemblySessionManager if progress " +
                            "tracking is required.", this);

            _sessionManager?.RegisterSocket(this);
        }

        private void OnApplicationQuit() => _isQuitting = true;

        /// <summary>
        /// Fired by Unity whenever this socket is reparented at runtime —
        /// re-assert world scale (1,1,1) so trigger/attach metrics stay valid.
        /// </summary>
        private void OnTransformParentChanged() => NormalizeWorldScale();

        /// <summary>
        /// Forces this socket's WORLD scale to (1,1,1) by cancelling the parent's
        /// lossy scale. All socket children (trigger collider, XRIAttach,
        /// SnapTransform) are authored in world metres and break under any other
        /// world scale. This makes "move the socket wherever you want" a supported
        /// workflow: position and rotation are free; scale is always corrected.
        /// </summary>
        private void NormalizeWorldScale()
        {
            Vector3 ps = transform.parent != null
                ? transform.parent.lossyScale
                : Vector3.one;

            transform.localScale = new Vector3(
                Mathf.Approximately(ps.x, 0f) ? 1f : 1f / ps.x,
                Mathf.Approximately(ps.y, 0f) ? 1f : 1f / ps.y,
                Mathf.Approximately(ps.z, 0f) ? 1f : 1f / ps.z);

            // Dividing by the parent scale only yields world scale 1 for a UNIFORM parent (or a
            // non-uniform one with no rotation relative to this socket). Otherwise the socket is
            // skewed, and every part snapped into it changes size — say so, once, by name.
            Vector3 s = transform.lossyScale;
            if (!_warnedScale &&
                (Mathf.Abs(s.x - 1f) > 0.01f || Mathf.Abs(s.y - 1f) > 0.01f || Mathf.Abs(s.z - 1f) > 0.01f))
            {
                _warnedScale = true;
                SDKLog.Warn($"[VRAssemblySDK] Socket '{SocketID}' cannot reach world scale (1,1,1) (it is {s.x:F3}, {s.y:F3}, {s.z:F3}): " +
                            "it sits under a rotated, non-uniformly scaled parent. Parts snapped into it will be resized or skewed. " +
                            "Move the socket under an unscaled object (the Tray menu builds slots that way).", this);
            }
        }

        private void OnDestroy()
        {
            _isQuitting = true;
            if (_backend == null) return;
            _backend.PartEntered      -= OnBackendPartEntered;
            _backend.PartExited       -= OnBackendPartExited;
            _backend.PartHoverEntered -= OnBackendPartHoverEntered;
            _backend.PartHoverExited  -= OnBackendPartHoverExited;
        }

        // ── Backend event handlers ───────────────────────────────────────────

        private void OnBackendPartEntered(Component candidate)
        {
            // The backend's acceptance predicate (CanAccept + RunValidators) has already approved this
            // candidate before this event fires — no need to revalidate here.
            var part = candidate?.GetComponent<AssemblablePart>();
            if (part == null) return;
            AcceptPart(part);
        }

        private void OnBackendPartExited(Component candidate)
        {
            if (_isQuitting) return;
            if (!isActiveAndEnabled) return;

            // Disabling the grab during FinalizeSnap fires an exit — that is our
            // own doing, not the player removing the part. Same for a locked
            // occupant: the backend deselecting a locked part must not free it.
            if (_finalizingSnap) return;
            if (_occupant != null && _occupant.IsLocked) return;

            ReleasePart();
        }

        private void OnBackendPartHoverEntered(Component candidate)
        {
            if (!IsEnabled || IsOccupied) return;
            var part = candidate?.GetComponent<AssemblablePart>();
            if (part != null && CanAccept(part))
                part.NotifyEnterSocketRange(this);
        }

        private void OnBackendPartHoverExited(Component candidate)
        {
            var part = candidate?.GetComponent<AssemblablePart>();
            part?.NotifyExitSocketRange(this);
        }

        // ── ISocket implementation ─────────────────────────────────────────

        /// <summary>
        /// SDK-level gate: checks occupied / enabled / legacy acceptsPartID.
        /// Does NOT run SnapValidators. The full pipeline (this + validators) is what
        /// the acceptance predicate installed on <see cref="ISocketBackend"/> at Awake runs.
        /// </summary>
        public bool CanAccept(IAssemblable part)
        {
            if (!IsEnabled)   return false;
            if (IsOccupied)   return false;
            if (part == null) return false;

            // Legacy single-ID filter — kept for backward compat with AssemblySocketData.
            // Prefer PartIDValidator for multi-ID or runtime-configurable setups.
            if (!string.IsNullOrEmpty(AcceptsPartID) && part.PartID != AcceptsPartID)
                return false;

            return true;
        }

        /// <summary>
        /// Runs all cached <see cref="SnapValidator"/> components against
        /// <paramref name="candidate"/>. Returns true when all active validators
        /// approve, or when no validators are present (open socket).
        /// </summary>
        public bool RunValidators(GameObject candidate)
        {
            foreach (var v in _validators)
            {
                if (v != null && v.isActiveAndEnabled && !v.Validate(candidate))
                    return false;
            }
            return true;
        }

        public void AcceptPart(IAssemblable part)
        {
            if (!CanAccept(part)) return;

            _occupant = part;

            // Finalization is deferred to end of frame. Locking the Rigidbody or
            // dropping the grab HERE (inside the backend's selectEntered processing)
            // gets overwritten: the interaction toolkit's own drop logic restores the
            // rigidbody state it stored at grab time (gravity ON, kinematic OFF)
            // AFTER this callback — which is exactly the "part regains gravity once
            // attached" bug. Order must be: backend fully releases → then we lock.
            StartCoroutine(FinalizeSnap(part));
        }

        private IEnumerator FinalizeSnap(IAssemblable part)
        {
            _finalizingSnap = true;

            // Let the backend finish this frame's interaction processing entirely.
            yield return new WaitForEndOfFrame();

            var mb = part as MonoBehaviour;
            if (mb == null || _isQuitting) { _finalizingSnap = false; yield break; }
            var t = mb.transform;

            // 1. End the part's interaction backend's involvement FIRST — forces its drop/restore logic (e.g.
            //    XRI's XRGrabInteractable.Drop(), which restores the rigidbody values it stored at grab time)
            //    to run NOW so nothing overwrites our lock below. (OnBackendPartExited is guarded by
            //    _finalizingSnap so the resulting exit doesn't call ReleasePart.)
            part.ForceReleaseGrab();

            // 2. Apply the permanent lock — runs after any backend restore.
            //    ORDER MATTERS: velocities must be zeroed BEFORE isKinematic=true;
            //    Unity 6 rejects velocity writes on kinematic bodies with a
            //    "not supported" warning per snap.
            var rb = mb.GetComponent<Rigidbody>();
            if (rb != null)
            {
                if (!rb.isKinematic)
                {
                    rb.linearVelocity  = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                }
                rb.isKinematic = true;
                rb.useGravity  = false;
            }

            // 3. Exact pose + parent. worldPositionStays keeps the part's own
            //    world scale — the socket aligns position/rotation ONLY and
            //    never rescales the grabbable target.
            Vector3 sizeBefore = t.lossyScale;
            t.SetPositionAndRotation(SnapTransform.position, SnapTransform.rotation);
            t.SetParent(SnapTransform, worldPositionStays: true);
            CheckSnappedSize(t, sizeBefore);

            // 4. SDK-level notification (state machine, session tracking).
            //    OnPartSnapped re-enables the grab for parts with lockOnSnap=false
            //    so they can be taken back out of the socket.
            part.OnPartSnapped(this);
            if (IsStaging) _sessionManager?.NotifyPartStaged(part.PartID, SocketID);
            else           _sessionManager?.NotifyPartSnapped(part.PartID, SocketID);

            _finalizingSnap = false;
        }

        /// <summary>
        /// Seats a part into this socket immediately and SILENTLY — exact pose,
        /// parented, kinematic, gravity off, state driven to Locked — with no
        /// snap notifications and no step advancement. Used by
        /// AssemblySessionManager.PreAssembleAll for maintenance sessions that
        /// begin fully assembled. Mirrors FinalizeSnap's lock exactly, minus the
        /// backend handoff (nothing is holding the part at session start) — the
        /// OnPartLocked() call below already disables grab via IPartInteractor.
        /// </summary>
        public void SeatSilently(AssemblablePart part)
        {
            if (part == null || IsOccupied) return;

            _occupant = part;

            var rb = part.GetComponent<Rigidbody>();
            if (rb != null)
            {
                if (!rb.isKinematic)
                {
                    rb.linearVelocity  = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                }
                rb.isKinematic = true;
                rb.useGravity  = false;
            }

            Transform t = part.transform;
            Vector3 sizeBefore = t.lossyScale;
            t.SetPositionAndRotation(SnapTransform.position, SnapTransform.rotation);
            t.SetParent(SnapTransform, worldPositionStays: true);
            CheckSnappedSize(t, sizeBefore);

            // Drive the state machine to Locked WITHOUT session notifications.
            part.OnPartSnapped(this);   // → Snapped (+ Locked when lockOnSnap)
            if (!part.IsLocked)
                part.OnPartLocked();    // pre-assembled parts always start locked
        }

        // A part must keep its world size when it is parented under a socket. If it does not, the socket's
        // parent chain is skewed — name the socket and the numbers instead of leaving a mystery resize.
        private void CheckSnappedSize(Transform part, Vector3 before)
        {
            Vector3 after = part.lossyScale;
            bool changed = RelativeDiff(before.x, after.x) > 0.02f || RelativeDiff(before.y, after.y) > 0.02f ||
                           RelativeDiff(before.z, after.z) > 0.02f;
            if (!changed) return;

            SDKLog.Warn($"[VRAssemblySDK] Part '{part.name}' changed size when snapped into socket '{SocketID}' " +
                        $"({before.x:F3},{before.y:F3},{before.z:F3}) -> ({after.x:F3},{after.y:F3},{after.z:F3}). " +
                        "The socket sits under a rotated, non-uniformly scaled parent; move it under an unscaled object.", this);
        }

        private static float RelativeDiff(float a, float b) =>
            Mathf.Abs(a - b) / Mathf.Max(Mathf.Abs(a), 1e-6f);

        /// <summary>
        /// Releases the occupant from this socket. <paramref name="beingGrabbed"/>
        /// = true means the release was triggered BY a grab in progress (armed
        /// part pulled out during a Remove step): the state is cleared but the
        /// Rigidbody is left alone, because the grabber (XRI or the desktop
        /// controller) already configured it and OnPartUnlocked would fight that.
        /// </summary>
        public void ReleasePart(bool beingGrabbed = false)
        {
            if (_occupant == null) return;

            var t        = (_occupant as MonoBehaviour)?.transform;
            var released = _occupant;
            _occupant    = null;

            if (t != null)
            {
                if (t.parent != null && !t.parent.gameObject.activeInHierarchy)
                    StartCoroutine(DeferredUnparent(t));
                else
                    t.SetParent(null, worldPositionStays: true);
            }

            if (!beingGrabbed)
                released.OnPartUnlocked();   // restore resting dynamics (Idle, gravity, grab)

            // Maintenance procedures: removal is session progress just like
            // snapping is. The session manager ignores this outside Remove steps.
            if (IsStaging) _sessionManager?.NotifyPartUnstaged(released.PartID, SocketID);
            else           _sessionManager?.NotifyPartRemoved(released.PartID, SocketID);
        }

        /// <summary>
        /// Arms this socket's occupant for removal (maintenance procedures).
        /// The part unlocks and becomes grabbable while staying seated; pulling
        /// it out runs the normal release path (dynamics restored, session
        /// notified). Re-capture while still seated is impossible — CanAccept
        /// rejects while IsOccupied. No-op on empty sockets.
        /// </summary>
        public void PrepareForRemoval()
        {
            (_occupant as AssemblablePart)?.UnlockForRemoval();
        }

        private IEnumerator DeferredUnparent(Transform t)
        {
            yield return null;
            if (t != null && !_isQuitting)
                t.SetParent(null, worldPositionStays: true);
        }

        public void SetEnabled(bool enabled)
        {
            if (_backend != null) _backend.SocketEnabled = enabled;
        }

        public void ResetSocket()
        {
            if (_occupant != null)
            {
                (_occupant as MonoBehaviour)?.transform.SetParent(null, worldPositionStays: true);
                _occupant = null;   // cleared first so the exit event below is a no-op
            }

            // Drop any backend hold on the part. Clearing our own bookkeeping is not enough: the backend's
            // interactor would keep pulling the part toward its attach point while the reset tries to put it
            // back where it started.
            _backend?.ForceRelease();

            // A snap still waiting for end-of-frame (FinalizeSnap) must not complete
            // after the reset and re-seat a part that was just returned to its start.
            StopAllCoroutines();
            _finalizingSnap = false;
            SetEnabled(true);
        }

        // ── Gizmos ────────────────────────────────────────────────────────

#if UNITY_EDITOR
        private void OnDrawGizmos()
        {
            if (VRAssemblySDKSettings.Instance != null && !VRAssemblySDKSettings.Instance.showDebugGizmos)
                return;

            Gizmos.color = IsOccupied ? Color.green : (IsEnabled ? Color.cyan : Color.gray);
            Gizmos.DrawWireCube(
                SnapTransform != null ? SnapTransform.position : transform.position,
                Vector3.one * 0.04f);
        }
#endif
    }
}
