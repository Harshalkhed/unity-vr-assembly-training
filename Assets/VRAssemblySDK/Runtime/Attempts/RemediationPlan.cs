using System;
using System.Collections.Generic;
using System.Linq;
using VRAssemblySDK;

namespace VRAssemblySDK.Attempts
{
    /// <summary>Whether another attempt may start right now.</summary>
    public enum RetryDecision
    {
        /// <summary>Nothing blocks another attempt.</summary>
        Allowed = 0,
        /// <summary>Policy requires the remediation guidance to be acknowledged before retrying (practice only ever gets this if the policy applies it).</summary>
        RequiresRemediationFirst = 1,
        /// <summary>Policy's maxAttempts has been reached — needs instructor review, not another attempt.</summary>
        Exhausted = 2,
    }

    /// <summary>One piece of guidance tied to a specific step that contributed to a failed attempt.</summary>
    [Serializable]
    public class RemediationItem
    {
        public string stepID;
        public string sopStepID;
        public string guidance;
        public bool isCritical;
    }

    /// <summary>
    /// What a learner (and instructor) should see after a scored attempt (PRD FR 3/6.5: remediation guidance,
    /// retry rules). Built once from an already-scored attempt — never re-derives pass/fail itself.
    /// </summary>
    [Serializable]
    public class RemediationPlan
    {
        public string attemptID;
        public bool passed;
        public RetryDecision retryDecision;
        public List<RemediationItem> items = new();
        public List<string> generalNotes = new();
    }

    /// <summary>
    /// Builds a <see cref="RemediationPlan"/> from an already-scored attempt. Pure function of its inputs — same
    /// score/record/definition/policy/attemptNumber always yields the same plan, so it can be recomputed later
    /// from stored evidence alone (same guarantee as <see cref="AttemptScorer"/>).
    /// </summary>
    public static class Remediator
    {
        public static RemediationPlan Build(AttemptScore score, AttemptRecord record, AssemblyDefinition definition,
                                             RemediationPolicy policy = null, int attemptNumber = 1)
        {
            policy = RemediationPolicy.Resolve(policy);
            var plan = new RemediationPlan { attemptID = score?.attemptID, passed = score?.passed ?? false };
            if (score == null) { plan.generalNotes.Add("No score — cannot build a remediation plan."); return plan; }

            plan.generalNotes.AddRange(score.notes);

            if (!plan.passed)
            {
                var stepsByID = definition?.steps?
                    .Where(s => s != null)
                    .ToDictionary(s => s.ResolvedStepID, s => s) ?? new Dictionary<string, AssemblyStepData>();

                foreach (var e in (record?.events ?? new List<AttemptEvent>()).Where(e => e != null && e.type == AttemptEventType.SafetyViolation))
                {
                    var item = new RemediationItem { stepID = e.stepID, sopStepID = e.sopStepID, isCritical = e.detail == "critical" };
                    item.guidance = stepsByID.TryGetValue(e.stepID ?? "", out var step)
                        ? Guidance(step)
                        : "Review this step with an instructor — its authored guidance could not be found.";
                    plan.items.Add(item);
                }

                if (plan.items.Count == 0 && score.outcome != AttemptOutcome.Completed)
                {
                    var snapshot = AttemptReplay.Snapshot(record, (record?.events?.Count ?? 0) - 1);
                    var lastStep = definition?.steps?.FirstOrDefault(s => s != null && s.stepIndex == snapshot.StepsCompleted);
                    plan.items.Add(new RemediationItem
                    {
                        stepID = lastStep?.ResolvedStepID,
                        sopStepID = lastStep?.sopStepID,
                        isCritical = false,
                        guidance = lastStep != null
                            ? $"Attempt was not completed — resume from: {Guidance(lastStep)}"
                            : "Attempt was not completed before any step finished.",
                    });
                }
            }

            plan.retryDecision = ComputeRetryDecision(plan, policy, attemptNumber);
            return plan;
        }

        private static string Guidance(AssemblyStepData step) =>
            !string.IsNullOrWhiteSpace(step.remediation) ? step.remediation :
            !string.IsNullOrWhiteSpace(step.hint) ? step.hint :
            !string.IsNullOrWhiteSpace(step.safetyNote) ? step.safetyNote :
            step.instruction;

        private static RetryDecision ComputeRetryDecision(RemediationPlan plan, RemediationPolicy policy, int attemptNumber)
        {
            if (plan.passed) return RetryDecision.Allowed;
            if (policy.maxAttempts > 0 && attemptNumber >= policy.maxAttempts) return RetryDecision.Exhausted;
            if (policy.requireRemediationBeforeRetry && plan.items.Count > 0) return RetryDecision.RequiresRemediationFirst;
            return RetryDecision.Allowed;
        }
    }
}
