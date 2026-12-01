using UnityEngine;

namespace VRAssemblySDK.Attempts
{
    /// <summary>
    /// How long a passed Assessment attempt keeps a learner certified on an assembly, and how early to flag an
    /// upcoming expiry (PRD 6.5/6.6: "curriculum enrollment, prerequisites, due dates, recertification").
    /// Create an asset to override; with none assigned the defaults below apply — certification never expires.
    /// </summary>
    [CreateAssetMenu(fileName = "RecertificationPolicy", menuName = "VR Assembly SDK/Training/Recertification Policy", order = 82)]
    public class RecertificationPolicy : ScriptableObject
    {
        [Tooltip("Days a passed Assessment attempt keeps the learner certified. 0 = never expires.")]
        public int validityDays = 0;

        [Tooltip("Days before expiry the status is reported as DueSoon instead of Certified. Ignored when validityDays is 0.")]
        public int warningDays = 30;

        private static RecertificationPolicy _default;

        /// <summary>Returns <paramref name="policy"/>, or a shared default instance when null.</summary>
        public static RecertificationPolicy Resolve(RecertificationPolicy policy)
        {
            if (policy != null) return policy;
            if (_default == null)
            {
                _default = CreateInstance<RecertificationPolicy>();
                _default.name = "[SDK] DefaultRecertificationPolicy";
                _default.hideFlags = HideFlags.HideAndDontSave;
            }
            return _default;
        }
    }
}
