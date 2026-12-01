using UnityEngine;
using UnityEngine.InputSystem;

namespace VRAssemblySDK.Desktop
{
    /// <summary>
    /// Third-person orbit camera for the non-XR (WebGL / desktop) frontend.
    ///
    /// CONTROLS:
    ///   Right-drag  — orbit around the focus point (pitch clamped)
    ///   Middle-drag — pan the focus point
    ///   Scroll      — zoom (dolly in perspective, size in orthographic)
    ///
    /// PERSPECTIVE vs ORTHOGRAPHIC: perspective is the default and recommended
    /// mode for assembly — depth cues matter when judging where a part goes.
    /// Tick "Orthographic" for an isometric puzzle aesthetic; zoom maps to
    /// orthographic size automatically.
    ///
    /// Attach to the scene camera. If no focus target is assigned, the rig
    /// auto-frames the bounds of all AssemblablePart meshes at Start.
    /// Uses the Input System (already an XRI dependency) so it works in
    /// projects with "Active Input Handling: Input System Package (New)".
    /// </summary>
    [RequireComponent(typeof(Camera))]
    [AddComponentMenu("VR Assembly SDK/Desktop/Desktop Camera Rig")]
    public class DesktopCameraRig : MonoBehaviour
    {
        [Header("Focus")]
        [Tooltip("Point the camera orbits around. Auto-framed from all " +
                 "AssemblablePart bounds when left empty.")]
        [SerializeField] private Transform _focusTarget;

        [Header("Projection")]
        [SerializeField] private bool  _orthographic = false;

        [Header("Orbit")]
        [SerializeField] private float _orbitSpeed   = 0.25f;  // deg per pixel
        [SerializeField] private float _minPitch     = -10f;
        [SerializeField] private float _maxPitch     = 80f;

        [Header("Zoom")]
        [SerializeField] private float _zoomSpeed    = 0.1f;
        [SerializeField] private float _minDistance  = 0.3f;
        [SerializeField] private float _maxDistance  = 15f;

        [Header("Pan")]
        [SerializeField] private float _panSpeed     = 0.002f; // metres per pixel per metre of distance

        private Camera  _camera;
        private Vector3 _focusPoint;
        private float   _distance = 2f;
        private float   _yaw      = 35f;
        private float   _pitch    = 30f;

        public Camera Camera => _camera;

        private void Awake()
        {
            _camera = GetComponent<Camera>();
        }

        private void Start()
        {
            _camera.orthographic = _orthographic;

            if (_focusTarget != null)
            {
                _focusPoint = _focusTarget.position;
            }
            else
            {
                AutoFrame();
            }

            ApplyTransform();
        }

        /// <summary>Frames the combined bounds of every AssemblablePart in the scene.</summary>
        public void AutoFrame()
        {
            bool hasBounds = false;
            Bounds b = default;

            foreach (var part in FindObjectsByType<Core.AssemblablePart>(FindObjectsSortMode.None))
            {
                foreach (var r in part.GetComponentsInChildren<Renderer>())
                {
                    if (!hasBounds) { b = r.bounds; hasBounds = true; }
                    else            { b.Encapsulate(r.bounds); }
                }
            }

            if (!hasBounds)
            {
                _focusPoint = Vector3.zero;
                return;
            }

            _focusPoint = b.center;
            _distance   = Mathf.Clamp(b.extents.magnitude * 2.5f, _minDistance, _maxDistance);
        }

        private void LateUpdate()
        {
            var mouse = Mouse.current;
            if (mouse == null) { ApplyTransform(); return; }

            Vector2 delta  = mouse.delta.ReadValue();
            float   scroll = mouse.scroll.ReadValue().y;

            // Orbit — right mouse button.
            if (mouse.rightButton.isPressed)
            {
                _yaw   += delta.x * _orbitSpeed;
                _pitch  = Mathf.Clamp(_pitch - delta.y * _orbitSpeed, _minPitch, _maxPitch);
            }

            // Pan — middle mouse button, scaled by distance so it feels constant.
            if (mouse.middleButton.isPressed)
            {
                float scale = _panSpeed * _distance;
                _focusPoint += transform.right * (-delta.x * scale)
                             + transform.up    * (-delta.y * scale);
            }

            // Zoom — scroll wheel. The assembly controller consumes scroll while
            // carrying a part (to adjust carry depth), signalled via ScrollClaimed.
            if (!ScrollClaimed && Mathf.Abs(scroll) > 0.01f)
            {
                _distance = Mathf.Clamp(
                    _distance * (1f - Mathf.Sign(scroll) * _zoomSpeed),
                    _minDistance, _maxDistance);
            }

            ApplyTransform();
        }

        /// <summary>
        /// Set true for a frame by DesktopAssemblyController while it uses the
        /// scroll wheel for carry-depth, so zoom doesn't fight it.
        /// </summary>
        public bool ScrollClaimed { get; set; }

        private void ApplyTransform()
        {
            Quaternion rot = Quaternion.Euler(_pitch, _yaw, 0f);
            transform.SetPositionAndRotation(
                _focusPoint - rot * Vector3.forward * _distance, rot);

            if (_camera.orthographic)
                _camera.orthographicSize = _distance * 0.5f;
        }
    }
}
