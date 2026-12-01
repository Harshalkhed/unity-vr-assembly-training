using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using VRAssemblySDK.Attempts;

namespace VRAssemblySDK.Tests
{
    /// <summary>Curriculum-level certification status built from a learner's attempt history (PRD 6.5/6.6).</summary>
    public class LearnerRecordTests
    {
        private static string Iso(DateTime dt) => dt.ToString("o", System.Globalization.CultureInfo.InvariantCulture);

        private static AttemptRecord Attempt(string learnerRef, string assemblyID, AttemptMode mode, DateTime endedAt, params AttemptEvent[] rest)
        {
            var events = new List<AttemptEvent> { new AttemptEvent { type = AttemptEventType.Started, utc = Iso(endedAt.AddMinutes(-5)) } };
            events.AddRange(rest);
            events.Add(new AttemptEvent { type = AttemptEventType.Completed, utc = Iso(endedAt) });
            return new AttemptRecord
            {
                attemptID = Guid.NewGuid().ToString(), learnerRef = learnerRef, assemblyID = assemblyID, mode = mode,
                contentRef = "A1#abc123def456", events = events,   // pinned — isolates certification logic from AttemptScorer's unpinned-assessment rule
            };
        }

        private static AttemptEvent CriticalViolation() => new AttemptEvent { type = AttemptEventType.SafetyViolation, detail = "critical" };

        [Test]
        public void NoAttempts_IsNeverCertified()
        {
            var record = LearnerRecordBuilder.Build(new List<AttemptRecord>(), "L1", "A1");

            Assert.AreEqual(CertificationStatus.NeverCertified, record.status);
            Assert.AreEqual(0, record.assessmentAttempts);
            Assert.IsEmpty(record.certifiedUtc ?? "");
        }

        [Test]
        public void PracticeAttempts_NeverCertify_EvenIfPassed()
        {
            var attempts = new List<AttemptRecord> { Attempt("L1", "A1", AttemptMode.Practice, DateTime.UtcNow) };
            var record = LearnerRecordBuilder.Build(attempts, "L1", "A1");

            Assert.AreEqual(CertificationStatus.NeverCertified, record.status);
            Assert.AreEqual(0, record.assessmentAttempts, "practice attempts are not counted toward certification");
        }

        [Test]
        public void PassedAssessment_WithNoExpiryPolicy_IsCertified_Indefinitely()
        {
            var attempts = new List<AttemptRecord> { Attempt("L1", "A1", AttemptMode.Assessment, DateTime.UtcNow.AddDays(-10)) };
            var record = LearnerRecordBuilder.Build(attempts, "L1", "A1");

            Assert.AreEqual(CertificationStatus.Certified, record.status);
            Assert.IsTrue(record.lastAttemptPassed);
            Assert.IsNotEmpty(record.certifiedUtc);
            Assert.IsTrue(string.IsNullOrEmpty(record.expiresUtc), "validityDays == 0 (default policy) means never expires");
        }

        [Test]
        public void FailedAssessment_OnlyAttempt_IsNeverCertified_ButRecordsTheAttempt()
        {
            var attempts = new List<AttemptRecord> { Attempt("L1", "A1", AttemptMode.Assessment, DateTime.UtcNow, CriticalViolation()) };
            var record = LearnerRecordBuilder.Build(attempts, "L1", "A1");

            Assert.AreEqual(CertificationStatus.NeverCertified, record.status);
            Assert.AreEqual(1, record.assessmentAttempts);
            Assert.IsFalse(record.lastAttemptPassed);
            Assert.IsNotEmpty(record.lastAttemptUtc);
        }

        [Test]
        public void LatestPassedAttempt_IsUsed_EvenIfAnEarlierOneFailed_OrALaterOneAlsoFailed()
        {
            var now = DateTime.UtcNow;
            var attempts = new List<AttemptRecord>
            {
                Attempt("L1", "A1", AttemptMode.Assessment, now.AddDays(-20), CriticalViolation()),  // failed
                Attempt("L1", "A1", AttemptMode.Assessment, now.AddDays(-10)),                        // passed — this one should win
                Attempt("L1", "A1", AttemptMode.Assessment, now.AddDays(-5), CriticalViolation()),    // failed again, most recent
            };
            var record = LearnerRecordBuilder.Build(attempts, "L1", "A1");

            Assert.AreEqual(3, record.assessmentAttempts);
            Assert.IsFalse(record.lastAttemptPassed, "the LAST attempt chronologically failed");
            Assert.AreEqual(CertificationStatus.Certified, record.status, "an earlier pass still certifies even though the most recent attempt failed");
            Assert.AreEqual(attempts[1].EndedUtc, record.certifiedUtc);
        }

        [Test]
        public void WithinValidity_IsCertified_NearExpiry_IsDueSoon_PastExpiry_IsExpired()
        {
            var policy = ScriptableObject.CreateInstance<RecertificationPolicy>();
            policy.validityDays = 30;
            policy.warningDays = 7;
            var certifiedAt = DateTime.UtcNow.AddDays(-20);
            var attempts = new List<AttemptRecord> { Attempt("L1", "A1", AttemptMode.Assessment, certifiedAt) };

            var fresh = LearnerRecordBuilder.Build(attempts, "L1", "A1", policy: policy, asOf: certifiedAt.AddDays(1));
            Assert.AreEqual(CertificationStatus.Certified, fresh.status);

            var dueSoon = LearnerRecordBuilder.Build(attempts, "L1", "A1", policy: policy, asOf: certifiedAt.AddDays(25)); // 5 days left
            Assert.AreEqual(CertificationStatus.DueSoon, dueSoon.status);

            var expired = LearnerRecordBuilder.Build(attempts, "L1", "A1", policy: policy, asOf: certifiedAt.AddDays(31));
            Assert.AreEqual(CertificationStatus.Expired, expired.status);
            Assert.IsNotEmpty(expired.expiresUtc);
        }

        [Test]
        public void DifferentLearnerOrAssembly_IsFilteredOut()
        {
            var attempts = new List<AttemptRecord>
            {
                Attempt("L1", "A1", AttemptMode.Assessment, DateTime.UtcNow),
                Attempt("L2", "A1", AttemptMode.Assessment, DateTime.UtcNow),
                Attempt("L1", "A2", AttemptMode.Assessment, DateTime.UtcNow),
            };
            var record = LearnerRecordBuilder.Build(attempts, "L1", "A1");

            Assert.AreEqual(1, record.assessmentAttempts);
        }

        [Test]
        public void SignOff_IsPassedThroughUnchanged_NeverDerived()
        {
            var signOff = new InstructorSignOff { signedBy = "J. Rao", signedUtc = Iso(DateTime.UtcNow), notes = "Observed, competent." };
            var record = LearnerRecordBuilder.Build(new List<AttemptRecord>(), "L1", "A1", signOff: signOff);

            Assert.AreSame(signOff, record.signOff);
            Assert.IsTrue(record.signOff.IsSigned);
        }

        [Test]
        public void NullAttemptsOrNullEntries_AreHandledWithoutThrowing()
        {
            LearnerRecord record = null;
            Assert.DoesNotThrow(() => record = LearnerRecordBuilder.Build(null, "L1", "A1"));
            Assert.AreEqual(CertificationStatus.NeverCertified, record.status);

            Assert.DoesNotThrow(() => LearnerRecordBuilder.Build(new List<AttemptRecord> { null }, "L1", "A1"));
        }
    }
}
