using System.Linq;
using NUnit.Framework;
using VRAssemblySDK.Attempts;

namespace VRAssemblySDK.Tests
{
    /// <summary>Replay folds a recorded attempt's events into the assembly's logical state at any point (PRD 6.4).</summary>
    public class AttemptReplayTests
    {
        private static AttemptEvent Ev(AttemptEventType type, string partID = null, string socketID = null, string detail = null, float t = 0f) =>
            new AttemptEvent { type = type, partID = partID, socketID = socketID, detail = detail, t = t };

        private static AttemptRecord Record(params AttemptEvent[] events) =>
            new AttemptRecord { attemptID = "a1", events = events.ToList() };

        [Test]
        public void Snapshot_BeforeAnything_IsEmpty()
        {
            var record = Record(Ev(AttemptEventType.Started), Ev(AttemptEventType.PartInstalled, "Bolt", "S_Bolt"));
            var snapshot = AttemptReplay.Snapshot(record, -1);

            Assert.AreEqual(-1, snapshot.EventIndex);
            Assert.IsEmpty(snapshot.SnappedParts);
            Assert.AreEqual(0, snapshot.StepsCompleted);
        }

        [Test]
        public void Snapshot_FoldsInstallRemoveStageUnstage_IntoCurrentSets()
        {
            var record = Record(
                Ev(AttemptEventType.Started),
                Ev(AttemptEventType.PartInstalled, "Bolt", "S_Bolt", t: 1f),
                Ev(AttemptEventType.PartInstalled, "Cover", "S_Cover", t: 2f),
                Ev(AttemptEventType.PartRemoved, "Bolt", "S_Bolt", t: 3f),
                Ev(AttemptEventType.PartStaged, "Bolt", t: 4f),
                Ev(AttemptEventType.PartUnstaged, "Bolt", t: 5f));

            var snapshot = AttemptReplay.Snapshot(record, record.events.Count - 1);

            Assert.IsFalse(snapshot.SnappedParts.ContainsKey("Bolt"), "removed");
            Assert.AreEqual("S_Cover", snapshot.SnappedParts["Cover"]);
            Assert.IsFalse(snapshot.StagedParts.Contains("Bolt"), "picked back up off the tray");
            Assert.AreEqual(5f, snapshot.ElapsedSeconds);
        }

        [Test]
        public void Snapshot_StagingThenInstalling_ClearsTheStagedFlag()
        {
            var record = Record(
                Ev(AttemptEventType.PartStaged, "Bolt"),
                Ev(AttemptEventType.PartInstalled, "Bolt", "S_Bolt"));

            var snapshot = AttemptReplay.Snapshot(record, 1);

            Assert.IsTrue(snapshot.SnappedParts.ContainsKey("Bolt"));
            Assert.IsFalse(snapshot.StagedParts.Contains("Bolt"), "a part that gets installed is no longer 'parked'");
        }

        [Test]
        public void Snapshot_CountsSteps_Gates_AndViolationsSeparately()
        {
            var record = Record(
                Ev(AttemptEventType.StepCompleted),
                Ev(AttemptEventType.StepCompleted),
                Ev(AttemptEventType.SafetyGateConfirmed, detail: "GATE-PPE"),
                Ev(AttemptEventType.SafetyViolation, partID: "Cover", detail: "critical"),
                Ev(AttemptEventType.SafetyViolation, partID: "Bolt", detail: "warning"));

            var snapshot = AttemptReplay.Snapshot(record, record.events.Count - 1);

            Assert.AreEqual(2, snapshot.StepsCompleted);
            Assert.IsTrue(snapshot.ConfirmedGates.Contains("GATE-PPE"));
            Assert.AreEqual(1, snapshot.CriticalViolations);
            Assert.AreEqual(1, snapshot.Warnings);
        }

        [Test]
        public void Snapshot_AtAnEarlierIndex_DoesNotSeeLaterEvents()
        {
            var record = Record(
                Ev(AttemptEventType.PartInstalled, "Bolt", "S_Bolt", t: 1f),
                Ev(AttemptEventType.PartInstalled, "Cover", "S_Cover", t: 2f));

            var snapshot = AttemptReplay.Snapshot(record, 0);

            Assert.IsTrue(snapshot.SnappedParts.ContainsKey("Bolt"));
            Assert.IsFalse(snapshot.SnappedParts.ContainsKey("Cover"), "event 1 hasn't happened yet at index 0");
            Assert.AreEqual(1f, snapshot.ElapsedSeconds);
        }

        [Test]
        public void Timeline_HasOneEntryPerEvent_WithMonotonicIndexAndTime()
        {
            var record = Record(
                Ev(AttemptEventType.Started, t: 0f),
                Ev(AttemptEventType.PartInstalled, "Bolt", "S_Bolt", t: 1f),
                Ev(AttemptEventType.Completed, t: 2f));

            var timeline = AttemptReplay.Timeline(record);

            Assert.AreEqual(3, timeline.Count);
            CollectionAssert.AreEqual(new[] { 0, 1, 2 }, timeline.Select(s => s.EventIndex).ToArray());
            CollectionAssert.AreEqual(new[] { 0f, 1f, 2f }, timeline.Select(s => s.ElapsedSeconds).ToArray());
            Assert.IsTrue(timeline[1].SnappedParts.ContainsKey("Bolt"));
        }

        [Test]
        public void Timeline_EntriesAreIndependentSnapshots_NotAliasedToEachOther()
        {
            var record = Record(
                Ev(AttemptEventType.PartInstalled, "Bolt", "S_Bolt"),
                Ev(AttemptEventType.PartRemoved, "Bolt", "S_Bolt"));

            var timeline = AttemptReplay.Timeline(record);

            Assert.IsTrue(timeline[0].SnappedParts.ContainsKey("Bolt"), "the first snapshot must still show Bolt installed");
            Assert.IsFalse(timeline[1].SnappedParts.ContainsKey("Bolt"));
        }

        [Test]
        public void NullOrEmptyRecord_IsHandledWithoutThrowing()
        {
            Assert.DoesNotThrow(() => AttemptReplay.Snapshot(null, 0));
            Assert.DoesNotThrow(() => AttemptReplay.Timeline(null));
            Assert.IsEmpty(AttemptReplay.Timeline(new AttemptRecord()));
        }

        [Test]
        public void Describe_NamesTheEventReadably()
        {
            StringAssert.Contains("Bolt", AttemptReplay.Describe(Ev(AttemptEventType.PartInstalled, "Bolt", "S_Bolt")));
            StringAssert.Contains("CRITICAL", AttemptReplay.Describe(Ev(AttemptEventType.SafetyViolation, "Cover", detail: "critical")));
        }
    }
}
