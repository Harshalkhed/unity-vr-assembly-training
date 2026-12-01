using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using VRAssemblySDK.Attempts;
using VRAssemblySDK.Core;
using VRAssemblySDK.UI.Instructor;

namespace VRAssemblySDK.Tests
{
    /// <summary>
    /// The instructor-facing Learner Certification panel (PRD 6.5/6.6) — a thin presentation layer over
    /// <see cref="LearnerRecordBuilder"/>. Most tests use the in-memory <c>Refresh(attempts, ...)</c> seam;
    /// one exercises the real disk-scanning path <c>Refresh()</c> uses in a scene.
    /// </summary>
    public class LearnerCertificationPanelTests
    {
        private readonly List<UnityEngine.Object> _cleanup = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup) if (o != null) UnityEngine.Object.DestroyImmediate(o);
            _cleanup.Clear();
        }

        private T Track<T>(T o) where T : UnityEngine.Object { _cleanup.Add(o); return o; }

        private static string Iso(DateTime dt) => dt.ToString("o", System.Globalization.CultureInfo.InvariantCulture);

        private static AttemptRecord Attempt(string learnerRef, string assemblyID, AttemptMode mode, DateTime endedAt) =>
            new AttemptRecord
            {
                attemptID = Guid.NewGuid().ToString(), learnerRef = learnerRef, assemblyID = assemblyID, mode = mode,
                contentRef = "A1#abc123def456",
                events = new List<AttemptEvent>
                {
                    new AttemptEvent { type = AttemptEventType.Started, utc = Iso(endedAt.AddMinutes(-5)) },
                    new AttemptEvent { type = AttemptEventType.Completed, utc = Iso(endedAt) },
                },
            };

        private LearnerCertificationPanel NewPanel()
        {
            var go = Track(new GameObject("Panel"));
            var p = go.AddComponent<LearnerCertificationPanel>();
            p.EnsureBuilt();
            return p;
        }

        [Test]
        public void InMemoryRefresh_BindsThePassedRecord_ToTheView()
        {
            var p = NewPanel();
            var attempts = new List<AttemptRecord> { Attempt("L1", "A1", AttemptMode.Assessment, DateTime.UtcNow.AddDays(-5)) };

            p.Refresh(attempts, "L1", "A1");

            Assert.IsNotNull(p.CurrentRecord);
            Assert.AreEqual(CertificationStatus.Certified, p.CurrentRecord.status);
            Assert.AreEqual("Certified", p.View.BadgeText);
            Assert.IsFalse(p.View.IsShowingEmptyState);
        }

        [Test]
        public void InMemoryRefresh_RaisesRecordUpdated_WithTheBuiltRecord()
        {
            var p = NewPanel();
            LearnerRecord raised = null;
            p.RecordUpdated += r => raised = r;

            p.Refresh(new List<AttemptRecord>(), "L1", "A1");

            Assert.IsNotNull(raised);
            Assert.AreEqual(CertificationStatus.NeverCertified, raised.status);
            Assert.AreEqual("NeverCertified", p.View.BadgeText);
        }

        [Test]
        public void NoLearnerOrAssemblyResolved_ShowsEmptyState_NotAnException()
        {
            var p = NewPanel();   // no _session, no _recorder wired — Refresh() must not throw
            Assert.DoesNotThrow(() => p.Refresh());

            Assert.IsNull(p.CurrentRecord);
            Assert.IsTrue(p.View.IsShowingEmptyState);
        }

        [Test]
        public void ExpiredCertification_ShowsExpiredBadge()
        {
            var policy = Track(ScriptableObject.CreateInstance<RecertificationPolicy>());
            policy.validityDays = 10;
            var p = NewPanel();
            typeof(LearnerCertificationPanel).GetField("_recertPolicy", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .SetValue(p, policy);
            var attempts = new List<AttemptRecord> { Attempt("L1", "A1", AttemptMode.Assessment, DateTime.UtcNow.AddDays(-30)) };

            p.Refresh(attempts, "L1", "A1");

            Assert.AreEqual(CertificationStatus.Expired, p.CurrentRecord.status);
            Assert.AreEqual("Expired", p.View.BadgeText);
        }

        [Test]
        public void SignOff_IsBoundToTheView_WhenProvided()
        {
            var p = NewPanel();
            var signOff = new InstructorSignOff { signedBy = "J. Rao", signedUtc = Iso(DateTime.UtcNow), notes = "ok" };

            p.Refresh(new List<AttemptRecord>(), "L1", "A1", signOff);

            Assert.AreSame(signOff, p.CurrentRecord.signOff);
        }

        [Test]
        public void DiskRefresh_ReadsRealAttemptFiles_AndBuildsTheSameResultAsInMemory()
        {
            var sessionGO = Track(new GameObject("Session"));
            var session = sessionGO.AddComponent<AssemblySessionManager>();
            var def = Track(ScriptableObject.CreateInstance<AssemblyDefinition>());
            def.assemblyID = "A1";
            typeof(AssemblySessionManager).GetField("_definition", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .SetValue(session, def);

            var recorderGO = Track(new GameObject("Recorder"));
            var recorder = recorderGO.AddComponent<AttemptRecorder>();
            string folder = "VRAssemblySDK/Tests/" + Guid.NewGuid().ToString("N");
            typeof(AttemptRecorder).GetField("_folder", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .SetValue(recorder, folder);
            recorder.LearnerRef = "L1";

            string dir = Path.Combine(Application.persistentDataPath, folder);
            Directory.CreateDirectory(dir);
            var attempt = Attempt("L1", "A1", AttemptMode.Assessment, DateTime.UtcNow.AddDays(-1));
            // Write it the same shape AttemptRecorder would: header line, then event lines (hash chain not needed — FromLines only needs attemptID on line 1).
            File.WriteAllLines(Path.Combine(dir, attempt.attemptID + ".jsonl"), new[]
            {
                JsonUtility.ToJson(attempt.Header()),
                JsonUtility.ToJson(attempt.events[0]),
                JsonUtility.ToJson(attempt.events[1]),
            });

            try
            {
                var p = NewPanel();
                typeof(LearnerCertificationPanel).GetField("_session", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    .SetValue(p, session);
                typeof(LearnerCertificationPanel).GetField("_recorder", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    .SetValue(p, recorder);

                p.Refresh();

                Assert.IsNotNull(p.CurrentRecord);
                Assert.AreEqual("L1", p.CurrentRecord.learnerRef);
                Assert.AreEqual("A1", p.CurrentRecord.assemblyID);
                Assert.AreEqual(1, p.CurrentRecord.assessmentAttempts);
            }
            finally
            {
                string testsDir = Path.Combine(Application.persistentDataPath, "VRAssemblySDK", "Tests");
                if (Directory.Exists(testsDir)) Directory.Delete(testsDir, recursive: true);
            }
        }
    }
}
