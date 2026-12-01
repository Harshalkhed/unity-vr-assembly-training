using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using VRAssemblySDK.Attempts;
using VRAssemblySDK.Core;

namespace VRAssemblySDK.Tests
{
    /// <summary>The attempt record: ordered, hash-chained, durable-or-reported, and fed by the session's events.</summary>
    public class AttemptTests
    {
        private sealed class FakeSink : IAttemptSink
        {
            public readonly List<string> Lines = new();
            public bool Fail;
            public bool TryWrite(string line) { if (Fail) return false; Lines.Add(line); return true; }
        }

        private readonly List<UnityEngine.Object> _cleanup = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup) if (o != null) UnityEngine.Object.DestroyImmediate(o);
            _cleanup.Clear();
        }

        private static AttemptEvent Ev(AttemptEventType type, string part = null, string step = "S1") =>
            new AttemptEvent { type = type, partID = part, stepID = step, sopStepID = "SOP-01", t = 1.23456f };

        private static AttemptLog NewLog(FakeSink sink, AttemptMode mode = AttemptMode.Practice) =>
            new AttemptLog(new AttemptRecord { mode = mode, assemblyID = "A1", sopVersion = "SOP-X r1", contentRef = "A1#abc" }, sink);

        // ── Log ───────────────────────────────────────────────────────────

        [Test]
        public void Log_WritesHeaderThenEvents_InOrder_WithSequenceAndChain()
        {
            var sink = new FakeSink();
            var log = NewLog(sink);
            log.Append(Ev(AttemptEventType.Started));
            log.Append(Ev(AttemptEventType.PartInstalled, "Bolt"));

            Assert.AreEqual(3, sink.Lines.Count, "header + 2 events");
            Assert.AreEqual(new[] { 0, 1 }, log.Record.events.Select(e => e.seq).ToArray());
            Assert.IsFalse(string.IsNullOrEmpty(log.Record.events[1].chain));
            Assert.AreNotEqual(log.Record.events[0].chain, log.Record.events[1].chain);
            Assert.IsFalse(log.SyncFailed);
            StringAssert.Contains("\"attemptID\"", sink.Lines[0]);
            StringAssert.DoesNotContain("PartInstalled", sink.Lines[0]);   // header carries no events
        }

        [Test]
        public void Log_FailedWrites_AreHeldReportedAndRetriedInOrder()
        {
            var sink = new FakeSink { Fail = true };
            var states = new List<bool>();
            var log = NewLog(sink);                       // header write already fails
            log.OnSyncStateChanged += states.Add;
            Assert.IsTrue(log.SyncFailed);

            log.Append(Ev(AttemptEventType.Started));
            log.Append(Ev(AttemptEventType.PartInstalled, "Bolt"));
            Assert.AreEqual(3, log.UnsentCount, "nothing is lost while the sink is down");
            Assert.AreEqual(2, log.Record.events.Count);

            sink.Fail = false;
            Assert.IsTrue(log.Flush());
            Assert.IsFalse(log.SyncFailed);
            Assert.AreEqual(0, log.UnsentCount);
            CollectionAssert.AreEqual(new[] { false }, states, "recovery is announced exactly once");

            // Order preserved: header first, then seq 0, 1.
            Assert.AreEqual(3, sink.Lines.Count);
            var rebuilt = AttemptRecord.FromLines(sink.Lines);
            Assert.AreEqual(new[] { 0, 1 }, rebuilt.events.Select(e => e.seq).ToArray());
        }

        [Test]
        public void Log_ThrowingSink_NeverThrowsIntoGameplay()
        {
            var log = new AttemptLog(new AttemptRecord(), new ThrowingSink());
            Assert.DoesNotThrow(() => log.Append(Ev(AttemptEventType.Started)));
            Assert.IsTrue(log.SyncFailed);
        }

        private sealed class ThrowingSink : IAttemptSink { public bool TryWrite(string line) => throw new IOException("disk gone"); }

        [Test]
        public void Log_AfterEnd_IsImmutable()
        {
            var log = NewLog(new FakeSink());
            log.Append(Ev(AttemptEventType.Started));
            log.Append(Ev(AttemptEventType.Completed));

            Assert.IsTrue(log.IsClosed);
            Assert.AreEqual(AttemptOutcome.Completed, log.Record.Outcome);
            Assert.IsNotNull(log.Record.EndedUtc);
            Assert.IsNull(log.Append(Ev(AttemptEventType.PartRemoved, "Bolt")));
            Assert.AreEqual(2, log.Record.events.Count);
        }

        // ── Record ────────────────────────────────────────────────────────

        [Test]
        public void Record_RoundTripsThroughLines_AndVerifiesIntact()
        {
            var sink = new FakeSink();
            var log = NewLog(sink, AttemptMode.Assessment);
            log.Append(Ev(AttemptEventType.Started));
            log.Append(Ev(AttemptEventType.StepCompleted));
            log.Append(Ev(AttemptEventType.Abandoned));

            var back = AttemptRecord.FromLines(sink.Lines);

            Assert.AreEqual(log.Record.attemptID, back.attemptID);
            Assert.AreEqual(AttemptMode.Assessment, back.mode);
            Assert.AreEqual("A1#abc", back.contentRef);
            Assert.AreEqual(AttemptOutcome.Abandoned, back.Outcome);
            Assert.AreEqual(1.235f, back.events[0].t, 1e-4f, "time is stored at millisecond precision");
            Assert.IsEmpty(back.Verify());
            Assert.IsNull(AttemptRecord.FromLines(new string[0]));
            Assert.IsNull(AttemptRecord.FromLines(new[] { "{ not json" }));
        }

        [Test]
        public void Verify_DetectsEditedRemovedAndTrailingEvents()
        {
            var sink = new FakeSink();
            var log = NewLog(sink);
            log.Append(Ev(AttemptEventType.Started));
            log.Append(Ev(AttemptEventType.PartInstalled, "Bolt"));
            log.Append(Ev(AttemptEventType.Completed));

            var edited = AttemptRecord.FromLines(sink.Lines);
            edited.events[1].partID = "Washer";
            Assert.IsTrue(edited.Verify().Any(p => p.StartsWith("AT-CHAIN")));

            var removed = AttemptRecord.FromLines(sink.Lines);
            removed.events.RemoveAt(1);
            Assert.IsTrue(removed.Verify().Any(p => p.StartsWith("AT-SEQ")));

            var damaged = AttemptRecord.FromLines(sink.Lines.Take(2).Concat(new[] { "garbage" }).Concat(sink.Lines.Skip(3)));
            Assert.IsTrue(damaged.Verify().Any(p => p.StartsWith("AT-UNREADABLE") || p.StartsWith("AT-SEQ") || p.StartsWith("AT-CHAIN")));
        }

        [Test]
        public void FileSink_AppendsLines_AndReportsFailureInsteadOfThrowing()
        {
            string dir = Path.Combine(Path.GetTempPath(), "vrsdk_attempts_" + Guid.NewGuid().ToString("N"));
            try
            {
                string file = Path.Combine(dir, "a.jsonl");
                var sink = new JsonLinesFileSink(file);
                Assert.IsTrue(sink.TryWrite("one"));
                Assert.IsTrue(sink.TryWrite("two"));
                CollectionAssert.AreEqual(new[] { "one", "two" }, File.ReadAllLines(file));

                // A path whose "directory" is really a file cannot be created, on any OS.
                var bad = new JsonLinesFileSink(Path.Combine(file, "child.jsonl"));
                Assert.IsFalse(bad.TryWrite("x"));
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }

        // ── Recorder (fed by the session's events) ────────────────────────

        private const BindingFlags NonPublic = BindingFlags.NonPublic | BindingFlags.Instance;

        private (AssemblySessionManager session, AttemptRecorder rec, FakeSink sink) Rig(AttemptMode mode = AttemptMode.Practice)
        {
            var def = ScriptableObject.CreateInstance<AssemblyDefinition>();
            def.assemblyID = "Assembly_001";
            def.steps.Add(new AssemblyStepData { stepID = "S1", sopStepID = "SOP-01" });
            def.steps.Add(new AssemblyStepData { stepID = "S2", sopStepID = "SOP-02" });
            var sop = ScriptableObject.CreateInstance<VRAssemblySDK.Sop.SopDefinition>(); sop.sopID = "SOP-AF-001"; sop.revision = "0.1";
            def.sop = sop;

            var go = new GameObject("Rig");
            var session = go.AddComponent<AssemblySessionManager>();
            typeof(AssemblySessionManager).GetField("_definition", NonPublic).SetValue(session, def);

            var rec = go.AddComponent<AttemptRecorder>();
            typeof(AttemptRecorder).GetField("_session", NonPublic).SetValue(rec, session);
            var sink = new FakeSink();
            rec.SinkOverride = sink;
            rec.Mode = mode;
            rec.LearnerRef = "learner-42";
            // Edit-mode tests may or may not have run OnEnable already: unsubscribe first so the events are wired exactly once.
            typeof(AttemptRecorder).GetMethod("OnDisable", NonPublic).Invoke(rec, null);
            typeof(AttemptRecorder).GetMethod("OnEnable", NonPublic).Invoke(rec, null);

            _cleanup.Add(def); _cleanup.Add(sop); _cleanup.Add(go);
            return (session, rec, sink);
        }

        // Raise a session event without needing the whole scene: C# events are backed by a same-named private field.
        private static void Raise(AssemblySessionManager s, string evt, params object[] args) =>
            ((Delegate)typeof(AssemblySessionManager).GetField(evt, NonPublic).GetValue(s))?.DynamicInvoke(args);

        [Test]
        public void Recorder_TracesARun_FromStartToCompletion_WithSopLinks()
        {
            var (s, rec, sink) = Rig(AttemptMode.Assessment);
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("not valid assessment evidence"));

            Raise(s, "OnSessionBegan");
            Raise(s, "OnPartSnappedToSocket", "Bolt", "Socket_Bolt");
            Raise(s, "OnStepAdvanced", 0, 1, false);
            Raise(s, "OnPartRemovedFromSocket", "Bolt");
            Raise(s, "OnSessionCompleted");

            var r = rec.Current.Record;
            CollectionAssert.AreEqual(
                new[] { AttemptEventType.Started, AttemptEventType.PartInstalled, AttemptEventType.StepCompleted, AttemptEventType.PartRemoved, AttemptEventType.Completed },
                r.events.Select(e => e.type).ToArray());

            Assert.AreEqual("Assembly_001", r.assemblyID);
            Assert.AreEqual("SOP-AF-001 r0.1", r.sopVersion);
            Assert.AreEqual(AttemptMode.Assessment, r.mode);
            Assert.AreEqual("learner-42", r.learnerRef);
            Assert.AreEqual("Bolt", r.events[1].partID);
            Assert.AreEqual("Socket_Bolt", r.events[1].socketID);
            Assert.AreEqual("S1", r.events[1].stepID);
            Assert.AreEqual("SOP-01", r.events[1].sopStepID, "each event names the SOP step it belongs to");
            Assert.AreEqual(AttemptOutcome.Completed, r.Outcome);
            Assert.IsEmpty(r.Verify());
            Assert.IsFalse(rec.SyncFailed);
            Assert.AreEqual(1 + r.events.Count, sink.Lines.Count);
        }

        [Test]
        public void Recorder_RecordsSafetyGateAndForbiddenAction()
        {
            var (s, rec, _) = Rig();

            Raise(s, "OnSessionBegan");
            Raise(s, "OnSafetyGateConfirmed", "GATE-PPE");
            Raise(s, "OnForbiddenActionAttempted", "Cover", "S1", true);

            var events = rec.Current.Record.events;
            Assert.AreEqual(AttemptEventType.SafetyGateConfirmed, events[1].type);
            Assert.AreEqual("GATE-PPE", events[1].detail);
            Assert.AreEqual(AttemptEventType.SafetyViolation, events[2].type);
            Assert.AreEqual("Cover", events[2].partID);
            Assert.AreEqual("critical", events[2].detail);
            Assert.IsEmpty(rec.Current.Record.Verify());
        }

        [Test]
        public void Recorder_RecordsActionReported_WithActionIDAndValue()
        {
            var (s, rec, _) = Rig();

            Raise(s, "OnSessionBegan");
            Raise(s, "OnActionReported", "Wrench_01", "Bolt", 2.5f);

            var e = rec.Current.Record.events[1];
            Assert.AreEqual(AttemptEventType.ActionReported, e.type);
            Assert.AreEqual("Bolt", e.partID);
            Assert.AreEqual("Wrench_01", e.socketID);
            Assert.AreEqual("2.5", e.detail);
            Assert.IsEmpty(rec.Current.Record.Verify());
        }

        [Test]
        public void Recorder_Reset_AbandonsTheAttempt_AndTheNextRunIsANewAttempt()
        {
            var (s, rec, _) = Rig();

            Raise(s, "OnSessionBegan");
            var first = rec.Current;
            Raise(s, "OnPartSnappedToSocket", "Bolt", "Socket_Bolt");
            Raise(s, "OnSessionReset");
            Raise(s, "OnSessionBegan");

            Assert.AreEqual(AttemptOutcome.Abandoned, first.Record.Outcome);
            Assert.AreEqual("session reset", first.Record.events.Last().detail);
            Assert.AreNotSame(first, rec.Current);
            Assert.AreNotEqual(first.Record.attemptID, rec.Current.Record.attemptID);
            Assert.AreEqual(AttemptOutcome.InProgress, rec.Current.Record.Outcome);
        }

        [Test]
        public void Recorder_Disabled_MidRun_AbandonsAndStopsRecording()
        {
            var (s, rec, _) = Rig();
            Raise(s, "OnSessionBegan");
            var log = rec.Current;

            typeof(AttemptRecorder).GetMethod("OnDisable", NonPublic).Invoke(rec, null);
            Raise(s, "OnPartSnappedToSocket", "Bolt", "Socket_Bolt");   // unsubscribed: must not be recorded

            Assert.AreEqual(AttemptOutcome.Abandoned, log.Record.Outcome);
            Assert.AreEqual(2, log.Record.events.Count);
        }

        [Test]
        public void Recorder_SinkFailure_IsSurfacedToTheCaller()
        {
            var (s, rec, sink) = Rig();
            sink.Fail = true;
            var states = new List<bool>();
            rec.OnSyncStateChanged += states.Add;
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("could not be written durably"));

            Raise(s, "OnSessionBegan");
            Assert.IsTrue(rec.SyncFailed);

            sink.Fail = false;
            Assert.IsTrue(rec.Flush());
            Assert.IsFalse(rec.SyncFailed);
            Assert.IsEmpty(AttemptRecord.FromLines(sink.Lines).Verify());
        }

        [Test]
        public void Recorder_UnpinnedAssessment_IsFlaggedAsInvalidEvidence()
        {
            var (s, rec, _) = Rig(AttemptMode.Assessment);
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("not valid assessment evidence"));
            Raise(s, "OnSessionBegan");
            Assert.IsTrue(string.IsNullOrEmpty(rec.Current.Record.contentRef));
        }
    }
}
