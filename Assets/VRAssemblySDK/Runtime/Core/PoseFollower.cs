using UnityEngine;

namespace VRAssemblySDK.Core
{
    /// <summary>
    /// Copies another object's world POSITION and ROTATION — never its scale — onto this one.
    ///
    /// Sockets must live under world scale (1,1,1): a part snapped under a skewed parent changes size.
    /// A tray or table is often a stretched cube or an FBX with an import scale, so tray slots are parented
    /// to an unscaled anchor carrying this component instead of to the tray itself, and still follow it
    /// if the tray is moved or animated.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    [AddComponentMenu("VR Assembly SDK/Pose Follower")]
    public class PoseFollower : MonoBehaviour
    {
        [SerializeField] private Transform _target;
        [SerializeField] private bool _followRotation = true;

        public Transform Target { get => _target; set { _target = value; Sync(); } }

        private void OnEnable() => Sync();

        // LateUpdate so a target moved by animation or a script this frame is followed the same frame.
        private void LateUpdate() => Sync();

        /// <summary>Snaps to the target now (also useful in the Editor).</summary>
        public void Sync()
        {
            if (_target == null) return;

            Vector3 p = _target.position;
            Quaternion r = _followRotation ? _target.rotation : transform.rotation;

            // Skip the write when nothing changed (this runs every frame; transform writes are not free).
            if ((transform.position - p).sqrMagnitude < 1e-10f &&
                Quaternion.Angle(transform.rotation, r) < 0.001f) return;

            transform.SetPositionAndRotation(p, r);
        }
    }
}
