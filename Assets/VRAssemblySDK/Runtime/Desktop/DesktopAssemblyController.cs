using UnityEngine;
using UnityEngine.InputSystem;
using VRAssemblySDK.Core;
using VRAssemblySDK.Interfaces;
using VRAssemblySDK.StateMachine;

namespace VRAssemblySDK.Desktop
{
    /// <summary>
    /// Mouse-driven assembly interaction for the non-XR (WebGL / desktop)
    /// frontend — the desktop counterpart of the XRI grab/socket pipeline.
    ///
    /// FLOW:
    ///   Hover a part   → highlight (same Hovered state the XR path uses)
    ///   Left-click     → pick up; the part follows the cursor ray
    ///   Scroll (held)  → move the carried part closer / further
    ///   Q / E (held)   → rotate the carried part around Y
    ///   Near socket    → HoveringSocket state fires → guide ghost / highlight
    ///   Release near   → AssemblySocket.AcceptPart — IDENTICAL snap, lock,
    ///                    session tracking, step advance as VR
    ///   Release away   → part drops back to Idle; its label pops back up
    ///
    /// ARCHITECTURE:
    ///   Pure input frontend. Drives AssemblablePart's public state API
    ///   (OnPartGrabbed / OnPartReleased / NotifyEnter-ExitSocketRange /
    ///   NotifyPointerHover) and AssemblySocket.AcceptPart. Owns NO assembly
    ///   state — the session manager, sequencing, ghosts, labels and scoring
    ///   all operate unmodified because they only observe the state machine.
    ///   Grabbable gating is read from AssemblablePart.GrabEnabled (whatever
    ///   backend the part uses), so SequentialAssemblyController's prerequisite
    ///   gating carries over 1:1.
    /// </summary>
    [AddComponentMenu("VR Assembly SDK/Desktop/Desktop Assembly Controller")]
    public class DesktopAssemblyController : MonoBehaviour, ISessionResettable
    {
        [Header("References (auto-found if null)")]
        [SerializeField] private DesktopCameraRig       _cameraRig;
        [SerializeField] private AssemblySessionManager _sessionManager;

        [Header("Carrying")]
        [Tooltip("Smoothing for the carried part following the cursor (0 = instant).")]
        [SerializeField] private float _followLerp   = 18f;
        [SerializeField] private float _minCarryDist = 0.3f;
        [SerializeField] private float _maxCarryDist = 8f;
        [SerializeField] private float _carryScrollSpeed = 0.25f;
        [SerializeField] private float _rotateSpeed  = 120f;   // deg/s on Q/E

        [Header("Snapping")]
        [Tooltip("Desktop mice are less precise than tracked hands — snap range " +
                 "is the authored snapDistance times this.")]
        [SerializeField] private float _snapDistanceMultiplier = 2.5f;

        [Header("Raycast")]
        [SerializeField] private LayerMask _pickMask = ~0;
        [SerializeField] private float     _pickRange = 50f;

        // ── State ──────────────────────────────────────────────────────────

        private Camera          _camera;
        private AssemblablePart _hovered;
        private AssemblablePart _carried;
        private Rigidbody       _carriedRb;
        private bool            _carriedWasKinematic;
        private float           _carryDistance;
        private AssemblySocket  _rangeSocket;    // socket currently in snap range

        private void Start()
        {
            if (_cameraRig == null)
                _cameraRig = FindAnyObjectByType<DesktopCameraRig>();
            if (_sessionManager == null)
                _sessionManager = FindAnyObjectByType<AssemblySessionManager>();
            _sessionManager?.RegisterResettable(this);   // a carried part must not outlive a reset

            _camera = _cameraRig != null ? _cameraRig.Camera : Camera.main;

            if (_camera == null)
                SDKLog.Warn("[VRAssemblySDK] DesktopAssemblyController: no camera found. " +
                            "Add a DesktopCameraRig to your scene camera.", this);
        }

        private void OnDestroy() => _sessionManager?.UnregisterResettable(this);

        /// <summary>
        /// Session reset: stop carrying. The part itself is restored by the session; without this the
        /// controller keeps dragging it to the cursor every frame after it has been put back.
        /// </summary>
        public void ResetForSession()
        {
            if (_cameraRig != null) _cameraRig.ScrollClaimed = false;
            _hovered?.NotifyPointerHoverExit();
            _hovered     = null;
            _carried     = null;
            _carriedRb   = null;
            _rangeSocket = null;
        }

        private void Update()
        {
            if (_camera == null) return;
            var mouse = Mouse.current;
            if (mouse == null) return;

            Ray ray = _camera.ScreenPointToRay(mouse.position.ReadValue());

            if (_carried == null)
            {
                UpdateHover(ray);

                if (mouse.leftButton.wasPressedThisFrame && _hovered != null)
                    BeginCarry(_hovered, ray);
            }
            else
            {
                UpdateCarry(ray, mouse);

                if (mouse.leftButton.wasReleasedThisFrame)
                    EndCarry();
            }
        }

        // ── Hover ──────────────────────────────────────────────────────────

        private void UpdateHover(Ray ray)
        {
            AssemblablePart hit = null;

            if (UnityEngine.Physics.Raycast(ray, out RaycastHit info, _pickRange, _pickMask,
                                QueryTriggerInteraction.Ignore))
                hit = info.collider.GetComponentInParent<AssemblablePart>();

            if (hit != null && !IsGrabbable(hit)) hit = null;
            if (hit == _hovered) return;

            _hovered?.NotifyPointerHoverExit();
            _hovered = hit;
            _hovered?.NotifyPointerHoverEnter();
        }

        // Same availability gate the XR path uses (XRI or Meta ISDK) — the one
        // SequentialAssemblyController toggles for prerequisite gating.
        private static bool IsGrabbable(AssemblablePart part) =>
            !part.IsLocked && !part.IsAssembled && part.GrabEnabled;

        // ── Carry ──────────────────────────────────────────────────────────

        private void BeginCarry(AssemblablePart part, Ray ray)
        {
            _hovered?.NotifyPointerHoverExit();
            _hovered = null;

            _carried       = part;
            _carriedRb     = part.GetComponent<Rigidbody>();
            _carryDistance = Vector3.Distance(ray.origin, part.transform.position);
            _carryDistance = Mathf.Clamp(_carryDistance, _minCarryDist, _maxCarryDist);

            if (_carriedRb != null)
            {
                _carriedWasKinematic = _carriedRb.isKinematic;
                if (!_carriedRb.isKinematic)
                {
                    _carriedRb.linearVelocity  = Vector3.zero;
                    _carriedRb.angularVelocity = Vector3.zero;
                }
                _carriedRb.isKinematic = true;   // cursor drives the transform
            }

            part.OnPartGrabbed();                // Idle/Hovered → Grabbed
        }

        private void UpdateCarry(Ray ray, Mouse mouse)
        {
            // Scroll adjusts carry depth; claim it so the camera doesn't zoom.
            float scroll = mouse.scroll.ReadValue().y;
            bool  claim  = Mathf.Abs(scroll) > 0.01f;
            if (_cameraRig != null) _cameraRig.ScrollClaimed = claim;
            if (claim)
                _carryDistance = Mathf.Clamp(
                    _carryDistance + Mathf.Sign(scroll) * _carryScrollSpeed,
                    _minCarryDist, _maxCarryDist);

            // Follow the cursor ray.
            Vector3 target = ray.origin + ray.direction * _carryDistance;
            Transform t = _carried.transform;
            t.position = _followLerp <= 0f
                ? target
                : Vector3.Lerp(t.position, target, 1f - Mathf.Exp(-_followLerp * Time.deltaTime));

            // Q/E rotate around world Y for placement flexibility.
            var kb = Keyboard.current;
            if (kb != null)
            {
                float dir = (kb.eKey.isPressed ? 1f : 0f) - (kb.qKey.isPressed ? 1f : 0f);
                if (dir != 0f)
                    t.Rotate(Vector3.up, dir * _rotateSpeed * Time.deltaTime, Space.World);
            }

            UpdateSocketRange();
        }

        private void UpdateSocketRange()
        {
            AssemblySocket socket = null;

            if (_sessionManager != null &&
                _sessionManager.TryGetSocketForPart(_carried.PartID, out var candidate) &&
                candidate.IsEnabled && !candidate.IsOccupied &&
                candidate.CanAccept(_carried))
            {
                float snapDist = ResolveSnapDistance(_carried, candidate)
                               * _snapDistanceMultiplier;
                float d = Vector3.Distance(
                    _carried.transform.position, candidate.SnapTransform.position);
                if (d <= snapDist) socket = candidate;
            }

            if (socket == _rangeSocket) return;

            // Range transitions drive HoveringSocket ⇄ Grabbed — the SAME states
            // the XR path produces, so hover ghosts and highlights just work.
            if (_rangeSocket != null) _carried.NotifyExitSocketRange(_rangeSocket);
            _rangeSocket = socket;
            if (_rangeSocket != null) _carried.NotifyEnterSocketRange(_rangeSocket);
        }

        private static float ResolveSnapDistance(AssemblablePart part, AssemblySocket socket)
        {
            if (part.PartData != null && part.PartData.snapDistanceOverride > 0f)
                return part.PartData.snapDistanceOverride;
            if (socket.SocketData != null && socket.SocketData.snapDistance > 0f)
                return socket.SocketData.snapDistance;
            return 0.05f;
        }

        private void EndCarry()
        {
            if (_cameraRig != null) _cameraRig.ScrollClaimed = false;

            var part   = _carried;
            var socket = _rangeSocket;
            _carried     = null;
            _rangeSocket = null;

            if (socket != null)
            {
                // Same finalization as VR: AcceptPart validates, locks the
                // rigidbody after any restore, sets the exact pose, parents,
                // notifies the session. Grabbed → Snapping is a legal transition.
                socket.AcceptPart(part);
            }
            else
            {
                if (_carriedRb != null)
                    _carriedRb.isKinematic = _carriedWasKinematic;
                part.OnPartReleased();           // Grabbed → Idle; label returns
            }

            _carriedRb = null;
        }
    }
}
