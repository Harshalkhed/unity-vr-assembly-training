using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using VRAssemblySDK.Attempts;

namespace VRAssemblySDK.Tests
{
    /// <summary>Remediator turns a scored attempt into learner-facing guidance and a retry decision (PRD FR 3/6.5).</summary>
    public class RemediationPlanTests
    {
        private static AttemptEvent Ev(AttemptEventType type, string partID = null, string stepID = null, string detail = null, float t = 0f) =>
            new AttemptEvent { type = type, partID = partID, stepID = stepID, detail = detail, t = t };

        private static AttemptRecord Record(AttemptMode mode, params AttemptEvent[] events) =>
            new AttemptRecord { attemptID = "a1", mode = mode, events = events.ToList() };

        private static AssemblyStepData Step(int index, string stepID, string remediation = null, string hint = null, string safetyNote = null, string instruction = null) =>
            new AssemblyStepData { stepIndex = index, stepID = stepID, remediation = remediation, hint = hint, safetyNote = safetyNote, instruction = instruction };

        private static AssemblyDefinition Definition(params AssemblyStepData[] steps)
        {
            var def = ScriptableObject.CreateInstance<AssemblyDefinition>();
            def.steps = steps.ToList();
            return def;
        }

        [Test]
        public void Passed_Attempt_HasNoItems_AndAllowsRetry()
        {
            var score = new AttemptScore { attemptID = "a1", passed = true, outcome = AttemptOutcome.Completed };
            var plan = Remediator.Build(score, Record(AttemptMode.Practice, Ev(AttemptEventType.Completed)), Definition());

            Assert.IsTrue(plan.passed);
            Assert.IsEmpty(plan.items);
            Assert.AreEqual(RetryDecision.Allowed, plan.retryDecision);
        }

        [Test]
        public void FailedWithCriticalViolation_ProducesItem_UsingRemediationFallbackChain()
        {
            var record = Record(AttemptMode.Assessment,
                Ev(AttemptEventType.SafetyViolation, partID: "Cover", stepID: "step-2", detail: "critical"));
            var score = new AttemptScore { attemptID = "a1", passed = false, outcome = AttemptOutcome.Completed,
                failReasons = { AttemptFailReason.CriticalSafetyViolation } };
            var definition = Definition(Step(2, "step-2", remediation: "Torque the cover bolts to spec before proceeding."));

            var plan = Remediator.Build(score, record, definition);

            Assert.AreEqual(1, plan.items.Count);
            Assert.AreEqual("step-2", plan.items[0].stepID);
            Assert.IsTrue(plan.items[0].isCritical);
            Assert.AreEqual("Torque the cover bolts to spec before proceeding.", plan.items[0].guidance);
        }

        [Test]
        public void GuidanceFallsBackTo_Hint_ThenSafetyNote_ThenInstruction_WhenRemediationIsEmpty()
        {
            var record = Record(AttemptMode.Assessment, Ev(AttemptEventType.SafetyViolation, stepID: "step-0", detail: "warning"));
            var score = new AttemptScore { attemptID = "a1", passed = false, outcome = AttemptOutcome.Completed };

            var hintOnly = Definition(Step(0, "step-0", hint: "Use the hint.", safetyNote: "note", instruction: "instr"));
            Assert.AreEqual("Use the hint.", Remediator.Build(score, record, hintOnly).items[0].guidance);

            var safetyOnly = Definition(Step(0, "step-0", safetyNote: "Mind the note.", instruction: "instr"));
            Assert.AreEqual("Mind the note.", Remediator.Build(score, record, safetyOnly).items[0].guidance);

            var instructionOnly = Definition(Step(0, "step-0", instruction: "Do the thing."));
            Assert.AreEqual("Do the thing.", Remediator.Build(score, record, instructionOnly).items[0].guidance);
        }

        [Test]
        public void AbandonedWithNoViolations_SurfacesTheNextUncompletedStep()
        {
            var record = Record(AttemptMode.Practice,
                Ev(AttemptEventType.StepCompleted, t: 1f),
                Ev(AttemptEventType.Abandoned, t: 2f));
            var score = new AttemptScore { attemptID = "a1", passed = false, outcome = AttemptOutcome.Abandoned };
            var definition = Definition(Step(0, "step-0"), Step(1, "step-1", instruction: "Install the cover."));

            var plan = Remediator.Build(score, record, definition);

            Assert.AreEqual(1, plan.items.Count);
            Assert.AreEqual("step-1", plan.items[0].stepID);
            Assert.IsFalse(plan.items[0].isCritical);
            StringAssert.Contains("Install the cover.", plan.items[0].guidance);
        }

        [Test]
        public void MissingStepInDefinition_FallsBackToAnInstructorReviewNote_WithoutThrowing()
        {
            var record = Record(AttemptMode.Assessment, Ev(AttemptEventType.SafetyViolation, stepID: "ghost-step", detail: "critical"));
            var score = new AttemptScore { attemptID = "a1", passed = false, outcome = AttemptOutcome.Completed };

            RemediationPlan plan = null;
            Assert.DoesNotThrow(() => plan = Remediator.Build(score, record, Definition()));
            Assert.AreEqual(1, plan.items.Count);
            StringAssert.Contains("instructor", plan.items[0].guidance);
        }

        [Test]
        public void MaxAttempts_Reached_ReportsExhausted_RegardlessOfRemediationFlag()
        {
            var score = new AttemptScore { attemptID = "a1", passed = false, outcome = AttemptOutcome.Completed };
            var record = Record(AttemptMode.Assessment, Ev(AttemptEventType.SafetyViolation, stepID: "step-0", detail: "warning"));
            var definition = Definition(Step(0, "step-0", instruction: "x"));
            var policy = ScriptableObject.CreateInstance<RemediationPolicy>();
            policy.maxAttempts = 2;

            var plan = Remediator.Build(score, record, definition, policy, attemptNumber: 2);

            Assert.AreEqual(RetryDecision.Exhausted, plan.retryDecision);
        }

        [Test]
        public void RequireRemediationBeforeRetry_BlocksWhenThereAreItems_AllowsWhenThereAreNone()
        {
            var policy = ScriptableObject.CreateInstance<RemediationPolicy>();
            policy.requireRemediationBeforeRetry = true;

            var withItem = Remediator.Build(
                new AttemptScore { attemptID = "a1", passed = false, outcome = AttemptOutcome.Completed },
                Record(AttemptMode.Assessment, Ev(AttemptEventType.SafetyViolation, stepID: "step-0", detail: "warning")),
                Definition(Step(0, "step-0", instruction: "x")), policy);
            Assert.AreEqual(RetryDecision.RequiresRemediationFirst, withItem.retryDecision);

            // Failed for a reason unrelated to any step (e.g. unpinned content) — no items, so nothing to acknowledge.
            var withoutItem = Remediator.Build(
                new AttemptScore { attemptID = "a1", passed = false, outcome = AttemptOutcome.Completed },
                Record(AttemptMode.Assessment, Ev(AttemptEventType.Completed)),
                Definition(Step(0, "step-0")), policy);
            Assert.AreEqual(RetryDecision.Allowed, withoutItem.retryDecision);
        }

        [Test]
        public void NullScore_IsHandledWithoutThrowing()
        {
            RemediationPlan plan = null;
            Assert.DoesNotThrow(() => plan = Remediator.Build(null, null, null));
            Assert.IsNotNull(plan);
            Assert.IsFalse(plan.passed);
        }
    }
}
