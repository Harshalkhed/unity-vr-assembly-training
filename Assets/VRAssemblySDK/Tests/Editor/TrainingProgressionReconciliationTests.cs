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
    /// TrainingProgressionSystem (live scoring) reconciled with AttemptScorer (durable, trail-based scoring) —
    /// see TrainingProgressionSystem's class doc. The critical bit under test: AttemptRecorder closes its record
    /// on the SAME completion before TrainingProgressionSystem reads it, even though the event CHANNEL
    /// TrainingProgressionSystem listens to fires earlier than the instance event AttemptRecorder listens to.
    /// </summary>
    public class TrainingProgressionReconciliationTests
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
        private static void Set(object target, string field, object value)
        {
            var f = target.GetType().GetField(field, NonPublic) ?? target.GetType().GetField(field, BindingFlags.Public | BindingFlags.Instance);
            f.SetValue(target, value);
        }
        private static void Invoke(object target, string method) =>
            target.GetType().GetMethod(method, NonPublic)?.Invoke(target, null);

        private sealed class NullSink : IAttemptSink { public bool TryWrite(string line) => true; }

        /// <param name="withRecorder">False = exercises the no-recorder fallback path.</param>
        /// <param name="forbidCover">True = also snaps a critically-forbidden part before completing.</param>
        private (AssemblySessionManager session, TrainingProgressionSystem training, AttemptRecorder recorder) Rig(
            bool withRecorder, bool forbidCover = false)
        {
            var def = Track(ScriptableObject.CreateInstance<AssemblyDefinition>());
            def.assemblyID = "A1"; def.mode = AssemblyMode.Ordered;
            def.parts.Add(Track(ScriptableObject.CreateInstance<AssemblyPartData>())); def.parts[0].partID = "Bolt";
            def.parts.Add(Track(ScriptableObject.CreateInstance<AssemblyPartData>())); def.parts[1].partID = "Cover";
            var step = new AssemblyStepData { stepIndex = 0, title = "Install bolt", requiredPartIDs = { "Bolt" } };
            if (forbidCover) { step.forbiddenPartIDs.Add("Cover"); step.isCritical = true; }
            def.steps.Add(step);

            var sessionGO = Track(new GameObject("Session"));
            var session = sessionGO.AddComponent<AssemblySessionManager>();
            Set(session, "_definition", def);

            var registry = Track(ScriptableObject.CreateInstance<AssemblyEventRegistry>());
            registry.onStepCompleted = Track(ScriptableObject.CreateInstance<StepCompletedEventChannel>());
            registry.onAssemblyCompleted = Track(ScriptableObject.CreateInstance<AssemblyCompletedEventChannel>());
            Set(session, "_events", registry);

            Invoke(session, "Awake");

            AttemptRecorder recorder = null;
            if (withRecorder)
            {
                var recGO = Track(new GameObject("Recorder"));
                recorder = recGO.AddComponent<AttemptRecorder>();
                Set(recorder, "_session", session);
                recorder.SinkOverride = new NullSink();
                Invoke(recorder, "OnDisable");   // ensure exactly-once subscription regardless of implicit AddComponent OnEnable
                Invoke(recorder, "OnEnable");
            }

            var trainingGO = Track(new GameObject("Training"));
            var training = trainingGO.AddComponent<TrainingProgressionSystem>();
            Set(training, "_events", registry);
            Set(training, "_session", session);
            if (recorder != null) Set(training, "_recorder", recorder);
            Invoke(training, "Start");   // subscribes to events AND to session.OnSessionCompleted, in that order

            session.BeginSession();   // real call: fires OnSessionBegan for real, starts the recorder's attempt
            return (session, training, recorder);
        }

        [Test]
        public void WithRecorder_ReconciledResult_MatchesAttemptScorer_OnTheClosedRecord()
        {
            var (session, training, recorder) = Rig(withRecorder: true);
            TrainingProgressionSystem.TrainingResult result = null;
            training.OnTrainingComplete += r => result = r;

            session.NotifyPartSnapped("Bolt", "S_Bolt");

            Assert.IsNotNull(result);
            Assert.IsTrue(result.Reconciled);
            Assert.IsTrue(result.Passed);
            Assert.IsEmpty(result.FailReasons);

            // The record AttemptRecorder closed is already Completed by the time we read it here — proves the
            // ordering: if it were still InProgress at reconciliation time, AttemptScorer would have failed it.
            Assert.AreEqual(AttemptOutcome.Completed, recorder.Current.Record.Outcome);
            var expected = AttemptScorer.Score(recorder.Current.Record);
            Assert.AreEqual(expected.overallScore, result.OverallScore, 1e-4f);
            Assert.AreEqual(expected.passed, result.Passed);
        }

        [Test]
        public void WithRecorder_CriticalViolationInTheTrail_FailsTheReconciledResult()
        {
            var (session, training, _) = Rig(withRecorder: true, forbidCover: true);
            TrainingProgressionSystem.TrainingResult result = null;
            training.OnTrainingComplete += r => result = r;
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("CRITICAL safety violation"));

            session.NotifyPartSnapped("Cover", "S_Cover");   // forbidden — recorded as a critical SafetyViolation
            session.NotifyPartSnapped("Bolt", "S_Bolt");     // completes the step/assembly

            Assert.IsNotNull(result);
            Assert.IsTrue(result.Reconciled);
            Assert.IsFalse(result.Passed, "a critical violation in the trail must fail the reconciled result even though the assembly itself completed");
            Assert.Contains(AttemptFailReason.CriticalSafetyViolation, result.FailReasons);
            Assert.AreEqual(0f, result.OverallScore);
        }

        [Test]
        public void WithoutRecorder_FallsBackToOwnFormula_Unreconciled()
        {
            var (session, training, recorder) = Rig(withRecorder: false);
            Assert.IsNull(recorder);
            TrainingProgressionSystem.TrainingResult result = null;
            training.OnTrainingComplete += r => result = r;

            session.NotifyPartSnapped("Bolt", "S_Bolt");

            Assert.IsNotNull(result);
            Assert.IsFalse(result.Reconciled);
            Assert.IsEmpty(result.FailReasons, "the fallback formula produces a score, not itemised reasons");
            // Own formula's own pass rule still applies and is exercised (not asserting the exact number, which
            // depends on the default time/accuracy/order weights — just that it ran, not AttemptScorer's).
        }
    }
}
