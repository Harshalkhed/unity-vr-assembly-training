using System.Linq;

namespace VRAssemblySDK.Attempts
{
    /// <summary>
    /// Turns a durable <see cref="AttemptRecord"/> into a pass/fail <see cref="AttemptScore"/> (PRD 6.5). Reads the
    /// record only — never live session state — so the same record always scores the same way, and an instructor
    /// or LMS can re-score a stored attempt without Unity running.
    ///
    /// Currently scored: safety-gate violations (critical and warning), completion, content pinning for Assessment
    /// attempts, and — when the policy sets <see cref="AttemptScoringPolicy.expertCompletionTime"/> — time against
    /// a benchmark (same formula the live <c>Sequence.TrainingProgressionSystem</c> uses, so the two don't disagree).
    /// NOT yet scored (each needs its own event first, which doesn't exist yet): hints/assistance used, and
    /// sequence/order (Ordered-mode sockets already enforce order at placement time, so an out-of-order *attempt*
    /// cannot happen there; Free mode raises no per-step event at all today, so there is nothing to score there either).
    ///
    /// This is the AUTHORITATIVE scorer: it is the one result that gets stored and that an instructor or LMS can
    /// recompute later from the record alone. <c>TrainingProgressionSystem</c>'s own live score is a preview only —
    /// see its class doc for how the two are reconciled.
    /// Pure runtime-safe C#; no Unity Object dependency beyond the policy asset.
    /// </summary>
    public static class AttemptScorer
    {
        public static AttemptScore Score(AttemptRecord record, AttemptScoringPolicy policy = null)
        {
            policy = AttemptScoringPolicy.Resolve(policy);
            var score = new AttemptScore();
            if (record == null) { score.notes.Add("No attempt record — cannot be scored."); score.failReasons.Add(AttemptFailReason.Abandoned); return score; }

            score.attemptID = record.attemptID;
            score.mode = record.mode;
            score.outcome = record.Outcome;

            var events = record.events ?? new System.Collections.Generic.List<AttemptEvent>();
            foreach (var e in events.Where(e => e != null))
            {
                if (e.type == AttemptEventType.StepCompleted) score.stepsCompleted++;
                else if (e.type == AttemptEventType.SafetyViolation)
                {
                    if (e.detail == "critical") score.criticalViolations++;
                    else score.warnings++;
                }
            }
            score.durationSeconds = events.Count > 0 ? events[events.Count - 1].t : 0f;

            // A critical violation voids accuracy outright — it is a definitional failure, not a point deduction.
            score.accuracyScore = score.criticalViolations > 0
                ? 0f
                : UnityEngine.Mathf.Clamp01(1f - score.warnings * policy.warningPenalty);
            score.timeScore = ComputeTimeScore(score.durationSeconds, policy.expertCompletionTime);

            // A critical violation tanks the number too, not just the pass/fail flag — the score should read as
            // what it means. expertCompletionTime defaults to 0 (timeWeight 0, accuracyWeight 1), so the default
            // policy blends to exactly accuracyScore — identical to before time scoring existed.
            score.overallScore = score.criticalViolations > 0
                ? 0f
                : UnityEngine.Mathf.Clamp01(score.accuracyScore * policy.accuracyWeight + score.timeScore * policy.timeWeight);

            if (score.criticalViolations > 0 && policy.criticalViolationAlwaysFails)
            {
                score.failReasons.Add(AttemptFailReason.CriticalSafetyViolation);
                score.notes.Add($"{score.criticalViolations} critical safety violation(s) — fails regardless of score.");
            }
            if (score.outcome != AttemptOutcome.Completed && policy.abandonedAlwaysFails)
            {
                score.failReasons.Add(AttemptFailReason.Abandoned);
                score.notes.Add($"Attempt was not completed (outcome: {score.outcome}).");
            }
            if (score.mode == AttemptMode.Assessment && string.IsNullOrEmpty(record.contentRef) && policy.unpinnedAssessmentAlwaysFails)
            {
                score.failReasons.Add(AttemptFailReason.UnpinnedAssessmentContent);
                score.notes.Add("Assessment attempt has no content manifest reference — not valid evidence.");
            }
            if (score.overallScore < policy.passThreshold)
            {
                score.failReasons.Add(AttemptFailReason.BelowPassThreshold);
                score.notes.Add($"Score {score.overallScore:P0} is below the {policy.passThreshold:P0} pass threshold" +
                                (score.warnings > 0 ? $" ({score.warnings} warning(s))." : "."));
            }

            score.passed = score.failReasons.Count == 0;
            if (score.passed) score.notes.Add($"Passed with score {score.overallScore:P0}.");
            return score;
        }

        /// <summary>Same curve as TrainingProgressionSystem.ComputeTimeScore: 1.0 at expertSeconds, decaying to 0 at 3x it. 0 or negative expertSeconds = not scored (returns 1).</summary>
        private static float ComputeTimeScore(float durationSeconds, float expertSeconds)
        {
            if (expertSeconds <= 0f) return 1f;
            float ratio = durationSeconds / expertSeconds;
            return UnityEngine.Mathf.Clamp01(1f - (ratio - 1f) / 2f);
        }
    }
}
