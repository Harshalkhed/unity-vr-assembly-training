using UnityEngine;

namespace VRAssemblySDK.Attempts
{
    /// <summary>
    /// Configurable pass/fail rules for <see cref="AttemptScorer"/> (PRD 6.5: "configurable pass thresholds...
    /// critical-failure rules"). Create an asset to override; with none assigned the defaults below apply.
    /// </summary>
    [CreateAssetMenu(fileName = "AttemptScoringPolicy", menuName = "VR Assembly SDK/Training/Attempt Scoring Policy", order = 80)]
    public class AttemptScoringPolicy : ScriptableObject
    {
        [Tooltip("Minimum overall score (0-1) to pass, before the critical-failure rules below are applied.")]
        [Range(0f, 1f)] public float passThreshold = 0.75f;

        [Tooltip("Score deducted per non-critical safety violation (warning).")]
        [Range(0f, 1f)] public float warningPenalty = 0.1f;

        [Tooltip("A critical safety violation (isCritical forbidden-action) always fails the attempt, regardless of score.")]
        public bool criticalViolationAlwaysFails = true;

        [Tooltip("An Assessment attempt with no valid content manifest reference always fails — it is not valid evidence.")]
        public bool unpinnedAssessmentAlwaysFails = true;

        [Tooltip("An attempt that was Abandoned (reset or recorder disabled before completion) always fails.")]
        public bool abandonedAlwaysFails = true;

        [Header("Time (optional — 0 disables time scoring, overallScore stays accuracy-only as before this existed)")]
        [Tooltip("Expert completion time in seconds. 0 = time is not scored. Score is 1.0 at this time, decaying to 0 at 3x it.")]
        public float expertCompletionTime = 0f;
        [Tooltip("Weight of the time dimension in overallScore. Only meaningful when expertCompletionTime > 0.")]
        [Range(0f, 1f)] public float timeWeight = 0f;
        [Tooltip("Weight of the accuracy (safety-compliance) dimension in overallScore.")]
        [Range(0f, 1f)] public float accuracyWeight = 1f;

        private static AttemptScoringPolicy _default;

        /// <summary>Returns <paramref name="policy"/>, or a shared default instance when null.</summary>
        public static AttemptScoringPolicy Resolve(AttemptScoringPolicy policy)
        {
            if (policy != null) return policy;
            if (_default == null)
            {
                _default = CreateInstance<AttemptScoringPolicy>();
                _default.name = "[SDK] DefaultAttemptScoringPolicy";
                _default.hideFlags = HideFlags.HideAndDontSave;
            }
            return _default;
        }
    }
}
