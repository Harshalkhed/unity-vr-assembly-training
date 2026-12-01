using System;
using System.Collections.Generic;

namespace VRAssemblySDK.Attempts
{
    /// <summary>Why an attempt failed. An attempt can fail for more than one reason at once.</summary>
    public enum AttemptFailReason
    {
        /// <summary>A forbidden action marked isCritical occurred — fails regardless of score (CLAUDE.md: critical errors explicit).</summary>
        CriticalSafetyViolation = 0,
        /// <summary>The overall score is below the policy's pass threshold.</summary>
        BelowPassThreshold = 1,
        /// <summary>The attempt was reset or the recorder was disabled before completion.</summary>
        Abandoned = 2,
        /// <summary>An Assessment attempt with no valid content manifest reference is not valid evidence.</summary>
        UnpinnedAssessmentContent = 3,
    }

    /// <summary>
    /// The scored outcome of one attempt (PRD 6.5): pass/fail with explicit, explainable reasons, read entirely
    /// from the durable <see cref="AttemptRecord"/> — never from live session state. Re-scoring the same record
    /// with the same policy always yields the same result.
    /// </summary>
    [Serializable]
    public class AttemptScore
    {
        public string attemptID;
        public AttemptMode mode;
        public AttemptOutcome outcome;
        public bool passed;
        public List<AttemptFailReason> failReasons = new();

        public int criticalViolations;
        public int warnings;
        public int stepsCompleted;
        public float durationSeconds;

        /// <summary>0–1. Safety-compliance only (critical/warning counts) — see AttemptScorer remarks for what else is not yet scored.</summary>
        public float accuracyScore;
        /// <summary>0–1. 1.0 (not scored) unless the policy's expertCompletionTime is set.</summary>
        public float timeScore;
        /// <summary>0–1. Policy-weighted blend of <see cref="accuracyScore"/> and <see cref="timeScore"/>; 0 outright when there is a critical violation.</summary>
        public float overallScore;

        /// <summary>Human-readable lines explaining the result — instructor-facing, not just a number (CLAUDE.md).</summary>
        public List<string> notes = new();
    }
}
