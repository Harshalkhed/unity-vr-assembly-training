using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using VRAssemblySDK.Attempts;
using VRAssemblySDK.Core;
using VRAssemblySDK.Events;
using VRAssemblySDK.Sequence;
using VRAssemblySDK.UI.ProcedureBoard;

namespace VRAssemblySDK.Tests
{
    /// <summary>
    /// The Procedure Board's retry-gate affordance: the RESET button reflects
    /// <see cref="TrainingProgressionSystem.CanRetry"/>/<see cref="TrainingProgressionSystem.CurrentRetryDecision"/>
    /// (PRD FR 3/6.5), and <see cref="ProcedureBoardController.ConfirmReset"/> goes through
    /// <see cref="TrainingProgressionSystem.TryRetry"/> instead of resetting unconditionally. Same real-event-flow
    /// rig as <see cref="RemediationGateTests"/>, with a board wired to the same session/training instances.
    /// </summary>
    public class ProcedureBoardRetryGateTests
    {
        private const BindingFlags NonPublic = BindingFlags.NonPublic | BindingFlags.Instance;
        private readonly System.Collections.Generic.List<Object> _cleanup = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup) if (o != null) Object.DestroyImmediate(o);
            _cleanup.Clear();
        }

        private T Track<T>(T o) where T : Object { _cleanup.Add(o); return o; }
        private static void Set(object target, string field, object value) =>
            (target.GetType().GetField(field, NonPublic) ?? target.GetType().GetField(field, BindingFlags.Public | BindingFlags.Instance))
                .SetValue(target, value);
        private static void Invoke(object target, string method) =>
            target.GetType().GetMethod(method, NonPublic)?.Invoke(target, null);

        private sealed class NullSink : IAttemptSink { public bool TryWrite(string line) => true; }

        private (AssemblySessionManager session, TrainingProgressionSystem training, AssemblyDefinition def) Rig(RemediationPolicy policy = null)
        {
            var def = Track(ScriptableObject.CreateInstance<AssemblyDefinition>());
            def.assemblyID = "A1"; def.mode = AssemblyMode.Ordered;
            def.parts.Add(Track(ScriptableObject.CreateInstance<AssemblyPartData>())); def.parts[0].partID = "Bolt";
            def.parts.Add(Track(ScriptableObject.CreateInstance<AssemblyPartData>())); def.parts[1].partID = "Cover";
            var step = new AssemblyStepData
            {
                stepIndex = 0, stepID = "step-0", title = "Install bolt", requiredPartIDs = { "Bolt" },
                forbiddenPartIDs = { "Cover" }, isCritical = true, remediation = "Do not install the cover here.",
            };
            def.steps.Add(step);

            var sessionGO = Track(new GameObject("Session"));
            var session = sessionGO.AddComponent<AssemblySessionManager>();
            Set(session, "_definition", def);

            var registry = Track(ScriptableObject.CreateInstance<AssemblyEventRegistry>());
            registry.onStepCompleted = Track(ScriptableObject.CreateInstance<StepCompletedEventChannel>());
            registry.onAssemblyCompleted = Track(ScriptableObject.CreateInstance<AssemblyCompletedEventChannel>());
            Set(session, "_events", registry);

            Invoke(session, "Awake");

            var recGO = Track(new GameObject("Recorder"));
            var recorder = recGO.AddComponent<AttemptRecorder>();
            Set(recorder, "_session", session);
            recorder.SinkOverride = new NullSink();
            Invoke(recorder, "OnDisable");
            Invoke(recorder, "OnEnable");

            var trainingGO = Track(new GameObject("Training"));
            var training = trainingGO.AddComponent<TrainingProgressionSystem>();
            Set(training, "_events", registry);
            Set(training, "_session", session);
            Set(training, "_recorder", recorder);
            if (policy != null) Set(training, "_remediationPolicy", policy);
            Invoke(training, "Start");

            session.BeginSession();
            return (session, training, def);
        }

        private ProcedureBoardController Board(AssemblySessionManager session, TrainingProgressionSystem training)
        {
            var go = Track(new GameObject("Board"));
            var c = go.AddComponent<ProcedureBoardController>();
            c.EnsureBuilt();
            Set(c, "_session", session);
            Set(c, "_training", training);
            return c;
        }

        private static void FailAnAttempt(AssemblySessionManager session)
        {
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("CRITICAL safety violation"));
            session.NotifyPartSnapped("Cover", "S_Cover");   // forbidden — critical SafetyViolation
            session.NotifyPartSnapped("Bolt", "S_Bolt");     // completes the step/assembly
        }

        [Test]
        public void NoTrainingComponent_ResetBehavesExactlyAsBeforeTheGateExisted()
        {
            var sessionGO = Track(new GameObject("Session"));
            var session = sessionGO.AddComponent<AssemblySessionManager>();
            var c = Track(new GameObject("Board")).AddComponent<ProcedureBoardController>();
            c.EnsureBuilt();
            Set(c, "_session", session);
            c.Present(null, 0, false);

            Assert.IsTrue(c.Actions.ResetInteractable);
            Assert.AreEqual("RESET", c.Actions.ResetLabelText);
        }

        [Test]
        public void PassedAttempt_ResetButtonIsNormal()
        {
            var (session, training, def) = Rig();
            session.NotifyPartSnapped("Bolt", "S_Bolt");
            var c = Board(session, training);
            c.Present(def, session.CurrentStepIndex, session.IsComplete);

            Assert.IsTrue(c.Actions.ResetInteractable);
            Assert.AreEqual("RESET", c.Actions.ResetLabelText);
        }

        [Test]
        public void MaxAttemptsExhausted_DisablesResetButton_AndShowsWhy()
        {
            var policy = Track(ScriptableObject.CreateInstance<RemediationPolicy>());
            policy.maxAttempts = 1;
            var (session, training, def) = Rig(policy);
            FailAnAttempt(session);
            var c = Board(session, training);
            c.Present(def, session.CurrentStepIndex, session.IsComplete);

            Assert.IsFalse(c.Actions.ResetInteractable);
            Assert.AreEqual("ATTEMPTS EXHAUSTED", c.Actions.ResetLabelText);
        }

        [Test]
        public void MaxAttemptsExhausted_ConfirmReset_DoesNothing_AndRaisesRetryBlocked()
        {
            var policy = Track(ScriptableObject.CreateInstance<RemediationPolicy>());
            policy.maxAttempts = 1;
            var (session, training, def) = Rig(policy);
            FailAnAttempt(session);
            var c = Board(session, training);
            c.Present(def, session.CurrentStepIndex, session.IsComplete);

            RetryDecision? blocked = null;
            int resetConfirmed = 0;
            c.RetryBlocked += d => blocked = d;
            c.ResetConfirmed += () => resetConfirmed++;

            c.ConfirmReset();   // simulates the (disabled) button being pressed anyway, e.g. via script/host API

            Assert.AreEqual(RetryDecision.Exhausted, blocked);
            Assert.AreEqual(0, resetConfirmed);
            Assert.AreEqual(1, training.AttemptNumber, "a blocked retry must not start a new attempt");
        }

        [Test]
        public void RequireRemediationBeforeRetry_ShowsAcknowledgeLabel_ThenNormalAfterAcknowledging()
        {
            var policy = Track(ScriptableObject.CreateInstance<RemediationPolicy>());
            policy.requireRemediationBeforeRetry = true;
            var (session, training, def) = Rig(policy);
            FailAnAttempt(session);
            var c = Board(session, training);
            c.Present(def, session.CurrentStepIndex, session.IsComplete);

            Assert.IsTrue(c.Actions.ResetInteractable, "the learner can still press it — to acknowledge, not to reset yet");
            Assert.AreEqual("REVIEW & RETRY", c.Actions.ResetLabelText);

            c.Actions.PressReset();   // first press: acknowledges, does NOT arm/confirm a reset — AcknowledgeRemediation() Refreshes internally

            Assert.AreEqual("RESET", c.Actions.ResetLabelText, "acknowledged — back to the normal reset flow");
        }

        [Test]
        public void AllowedRetry_ConfirmReset_GoesThroughTheRealSessionReset_AndBumpsAttemptNumber()
        {
            var (session, training, def) = Rig();   // default policy — always allowed
            FailAnAttempt(session);
            var c = Board(session, training);
            c.Present(def, session.CurrentStepIndex, session.IsComplete);

            int resetConfirmed = 0;
            c.ResetConfirmed += () => resetConfirmed++;

            c.ConfirmReset();

            Assert.AreEqual(1, resetConfirmed);
            Assert.AreEqual(2, training.AttemptNumber);
            Assert.IsNull(training.CurrentRemediationPlan, "a successful retry clears the stale plan");
        }

        [Test]
        public void FailedStep_ShowsRemediationGuidance_InTheDetailPanel_WhenFocused()
        {
            var (session, training, def) = Rig();
            FailAnAttempt(session);
            var c = Board(session, training);
            c.Present(def, session.CurrentStepIndex, session.IsComplete);

            c.SelectProcedureStep(0);   // the only step — also the one flagged in the plan

            Assert.IsTrue(c.Detail.RemediationVisible);
        }

        [Test]
        public void PassedAttempt_DetailPanel_NeverShowsARemediationSection()
        {
            var (session, training, def) = Rig();
            session.NotifyPartSnapped("Bolt", "S_Bolt");
            var c = Board(session, training);
            c.Present(def, session.CurrentStepIndex, session.IsComplete);

            c.SelectProcedureStep(0);

            Assert.IsFalse(c.Detail.RemediationVisible);
        }
    }
}
