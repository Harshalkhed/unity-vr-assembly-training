using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace VRAssemblySDK.Attempts
{
    /// <summary>Where a learner stands on one assembly, right now, relative to <see cref="RecertificationPolicy"/>.</summary>
    public enum CertificationStatus
    {
        /// <summary>No passed Assessment attempt exists for this learner/assembly.</summary>
        NeverCertified = 0,
        /// <summary>Certified and not within the warning window.</summary>
        Certified = 1,
        /// <summary>Certified, but within <see cref="RecertificationPolicy.warningDays"/> of expiring.</summary>
        DueSoon = 2,
        /// <summary>Was certified; validity has elapsed.</summary>
        Expired = 3,
    }

    /// <summary>
    /// A human decision recorded against a learner/assembly pair — not derived from attempt data, since no
    /// amount of trail evidence substitutes for an instructor's actual sign-off (PRD 6.5 "instructor sign-off").
    /// </summary>
    [Serializable]
    public class InstructorSignOff
    {
        public string signedBy;
        [UnityEngine.Tooltip("ISO-8601 UTC, same format as AttemptRecord timestamps.")]
        public string signedUtc;
        public string notes;

        public bool IsSigned => !string.IsNullOrWhiteSpace(signedBy);
    }

    /// <summary>
    /// Curriculum-level status for one learner on one assembly (PRD 6.5/6.6: completion records, skill status,
    /// recertification, instructor sign-off) — built from that learner's <see cref="AttemptRecord"/>s, not stored
    /// by this SDK long-term. The larger LMS owns organizations/courses/curricula (PRD 6.6); this is the piece the
    /// SDK can answer on its own from local evidence: is this learner currently certified on THIS assembly.
    /// </summary>
    [Serializable]
    public class LearnerRecord
    {
        public string learnerRef;
        public string assemblyID;

        public int assessmentAttempts;
        public string lastAttemptUtc;
        public bool lastAttemptPassed;

        [UnityEngine.Tooltip("End time of the most recent PASSED Assessment attempt. Empty = never certified.")]
        public string certifiedUtc;
        [UnityEngine.Tooltip("Empty = never certified, or certified with no expiry (policy.validityDays == 0).")]
        public string expiresUtc;

        public CertificationStatus status;
        public InstructorSignOff signOff;
    }

    /// <summary>
    /// Builds a <see cref="LearnerRecord"/> from a learner's attempt history. Pure function of its inputs — reads
    /// only already-recorded <see cref="AttemptRecord"/>s (never live session state), same discipline as
    /// <see cref="AttemptScorer"/>/<see cref="Remediator"/>, so a stored history always yields the same record.
    /// Practice attempts never certify (CLAUDE.md: "keep practice and formal assessment modes distinct") — only
    /// <see cref="AttemptMode.Assessment"/> attempts are considered.
    /// </summary>
    public static class LearnerRecordBuilder
    {
        public static LearnerRecord Build(IEnumerable<AttemptRecord> attempts, string learnerRef, string assemblyID,
                                           AttemptScoringPolicy scoringPolicy = null, RecertificationPolicy policy = null,
                                           DateTime? asOf = null, InstructorSignOff signOff = null)
        {
            policy = RecertificationPolicy.Resolve(policy);
            var now = asOf ?? DateTime.UtcNow;
            var record = new LearnerRecord { learnerRef = learnerRef, assemblyID = assemblyID, signOff = signOff };

            var assessments = (attempts ?? Enumerable.Empty<AttemptRecord>())
                .Where(a => a != null && a.mode == AttemptMode.Assessment && a.learnerRef == learnerRef && a.assemblyID == assemblyID)
                .OrderBy(a => ParseUtc(a.EndedUtc) ?? DateTime.MinValue)
                .ToList();

            record.assessmentAttempts = assessments.Count;
            if (assessments.Count == 0) { record.status = CertificationStatus.NeverCertified; return record; }

            var last = assessments[assessments.Count - 1];
            record.lastAttemptUtc = last.EndedUtc;
            record.lastAttemptPassed = AttemptScorer.Score(last, scoringPolicy).passed;

            AttemptRecord latestPassed = null;
            for (int i = assessments.Count - 1; i >= 0; i--)
            {
                if (AttemptScorer.Score(assessments[i], scoringPolicy).passed) { latestPassed = assessments[i]; break; }
            }

            if (latestPassed == null) { record.status = CertificationStatus.NeverCertified; return record; }

            var certifiedAt = ParseUtc(latestPassed.EndedUtc) ?? now;
            record.certifiedUtc = latestPassed.EndedUtc;

            if (policy.validityDays <= 0)
            {
                record.status = CertificationStatus.Certified;
                return record;
            }

            var expiresAt = certifiedAt.AddDays(policy.validityDays);
            record.expiresUtc = expiresAt.ToString("o", CultureInfo.InvariantCulture);

            if (now >= expiresAt) record.status = CertificationStatus.Expired;
            else if (now >= expiresAt.AddDays(-Math.Max(0, policy.warningDays))) record.status = CertificationStatus.DueSoon;
            else record.status = CertificationStatus.Certified;

            return record;
        }

        private static DateTime? ParseUtc(string iso) =>
            !string.IsNullOrEmpty(iso) && DateTime.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt)
                ? dt : (DateTime?)null;
    }
}
