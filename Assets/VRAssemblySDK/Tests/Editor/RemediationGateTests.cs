using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using VRAssemblySDK.Attempts;
using VRAssemblySDK.Core;
using VRAssemblySDK.Events;
using VRAssemblySDK.Sequence;

namespace VRAssemblySDK.Tests
{
    /// <summary>
    /// TrainingProgressionSystem's remediation retry gate (<see cref="TrainingProgressionSystem.TryRetry"/>,
    /// <see cref="TrainingProgressionSystem.CanRetry"/>) — built on top of the same reconciliation rig as
    /// <see cref="TrainingProgressionReconciliationTests"/>, with a forbidden/critical part to force a failure
    /// the gate has something to act on.
    /// </summary>
    public class RemediationGateTests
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

        private (AssemblySessionManager session, TrainingProgressionSystem training, AttemptRecorder recorder) Rig(RemediationPolicy policy = null)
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
            return (session, training, recorder);
        }

        private void FailAnAttempt(AssemblySessionManager session)
        {
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("CRITICAL safety violation"));
            session.NotifyPartSnapped("Cover", "S_Cover");   // forbidden — critical SafetyViolation
            session.NotifyPartSnapped("Bolt", "S_Bolt");     // completes the step/assembly
        }

        [Test]
        public void PassedAttempt_HasNoPlan_AndRetryIsAllowed()
        {
            var (session, training, _) = Rig();
            session.NotifyPartSnapped("Bolt", "S_Bolt");

            Assert.IsNull(training.CurrentRemediationPlan);
            Assert.AreEqual(RetryDecision.Allowed, training.CurrentRetryDecision);
            Assert.IsTrue(training.CanRetry);
        }

        [Test]
        public void FailedAttempt_BuildsAPlan_WithGuidanceFromTheViolatedStep()
        {
            var (session, training, _) = Rig();
            FailAnAttempt(session);

            Assert.IsNotNull(training.CurrentRemediationPlan);
            Assert.IsFalse(training.CurrentRemediationPlan.passed);
            Assert.AreEqual(1, training.CurrentRemediationPlan.items.Count);
            Assert.AreEqual("Do not install the cover here.", training.CurrentRemediationPlan.items[0].guidance);
            Assert.IsTrue(training.CurrentRemediationPlan.items[0].isCritical);
        }

        [Test]
        public void DefaultPolicy_AllowsRetry_DespiteTheFailure()
        {
            var (session, training, _) = Rig();
            FailAnAttempt(session);

            Assert.AreEqual(RetryDecision.Allowed, training.CurrentRetryDecision);
            Assert.IsTrue(training.CanRetry);
        }

        [Test]
        public void MaxAttemptsReached_BlocksTryRetry_AndRaisesOnRetryBlocked()
        {
            var policy = Track(ScriptableObject.CreateInstance<RemediationPolicy>());
            policy.maxAttempts = 1;
            var (session, training, _) = Rig(policy);
            FailAnAttempt(session);

            RetryDecision? blocked = null;
            training.OnRetryBlocked += d => blocked = d;

            Assert.IsFalse(training.CanRetry);
            Assert.IsFalse(training.TryRetry());
            Assert.AreEqual(RetryDecision.Exhausted, blocked);
            Assert.AreEqual(1, training.AttemptNumber, "a blocked retry must not start a new attempt");
        }

        [Test]
        public void RequireRemediationBeforeRetry_BlocksUntilAcknowledged_ThenAllows()
        {
            var policy = Track(ScriptableObject.CreateInstance<RemediationPolicy>());
            policy.requireRemediationBeforeRetry = true;
            var (session, training, _) = Rig(policy);
            FailAnAttempt(session);

            Assert.IsFalse(training.CanRetry);

            training.AcknowledgeRemediation();

            Assert.IsTrue(training.CanRetry);
            Assert.IsTrue(training.TryRetry());
            Assert.AreEqual(2, training.AttemptNumber, "an allowed retry must go through the real session reset and re-arm bookkeeping");
        }

        [Test]
        public void SuccessfulTryRetry_ClearsThePreviousPlan_ForTheNewAttempt()
        {
            var policy = Track(ScriptableObject.CreateInstance<RemediationPolicy>());
            policy.requireRemediationBeforeRetry = true;
            var (session, training, _) = Rig(policy);
            FailAnAttempt(session);
            training.AcknowledgeRemediation();

            Assert.IsTrue(training.TryRetry());

            Assert.IsNull(training.CurrentRemediationPlan);
            Assert.AreEqual(RetryDecision.Allowed, training.CurrentRetryDecision);
        }
    }
}
