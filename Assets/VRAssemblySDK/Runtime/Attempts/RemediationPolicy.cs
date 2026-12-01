using UnityEngine;

namespace VRAssemblySDK.Attempts
{
    /// <summary>
    /// Retry rules for a failed attempt (PRD 6.5: "configurable pass thresholds, mandatory steps, critical-
    /// failure rules, retries, and review"). Create an asset to override; with none assigned the defaults below
    /// apply — unlimited retries, remediation shown but not enforced (matches behaviour from before this existed).
    /// </summary>
    [CreateAssetMenu(fileName = "RemediationPolicy", menuName = "VR Assembly SDK/Training/Remediation Policy", order = 81)]
    public class RemediationPolicy : ScriptableObject
    {
        [Tooltip("Maximum attempts before retry is blocked pending instructor review. 0 = unlimited.")]
        public int maxAttempts = 0;

        [Tooltip("A failed Assessment attempt with flagged steps must have its remediation acknowledged " +
                 "(RemediationPlan.Acknowledge) before another attempt is allowed. Practice attempts are never blocked.")]
        public bool requireRemediationBeforeRetry = false;

        private static RemediationPolicy _default;

        /// <summary>Returns <paramref name="policy"/>, or a shared default instance when null.</summary>
        public static RemediationPolicy Resolve(RemediationPolicy policy)
        {
            if (policy != null) return policy;
            if (_default == null)
            {
                _default = CreateInstance<RemediationPolicy>();
                _default.name = "[SDK] DefaultRemediationPolicy";
                _default.hideFlags = HideFlags.HideAndDontSave;
            }
            return _default;
        }
    }
}
