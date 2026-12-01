using UnityEngine;
using VRAssemblySDK.Core;

namespace VRAssemblySDK.Snap
{
    /// <summary>
    /// Validator that only accepts a part when the session's current assembly step
    /// is at or beyond the part's <see cref="AssemblyPartData.assemblyStepIndex"/>.
    ///
    /// Attach to a socket to enforce ordered assembly: a later-step socket will
    /// reject all parts until earlier steps are complete.
    /// </summary>
    [AddComponentMenu("VR Assembly SDK/Snap/Assembly Step Validator")]
    public class AssemblyStepValidator : SnapValidator
    {
        [Tooltip("Minimum step index that must be reached before this socket accepts parts. " +
                 "-1 = always open.")]
        [SerializeField] private int _minimumStepIndex = -1;

        [Header("Session Manager (auto-found if null)")]
        [SerializeField] private AssemblySessionManager _sessionManager;

        protected override void OnEnable()
        {
            if (_sessionManager == null) _sessionManager = FindAnyObjectByType<AssemblySessionManager>();
        }

        public override bool Validate(GameObject candidatePart)
        {
            if (_minimumStepIndex < 0)
                return true;

            if (_sessionManager == null)
                return true;

            return _sessionManager.CurrentStepIndex >= _minimumStepIndex;
        }
    }
}
