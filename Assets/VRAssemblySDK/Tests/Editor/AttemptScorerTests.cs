using System.Linq;
using NUnit.Framework;
using UnityEngine;
using VRAssemblySDK.Attempts;

namespace VRAssemblySDK.Tests
{
    /// <summary>Scoring reads the durable attempt trail into pass/fail (PRD 6.5).</summary>
    public class AttemptScorerTests
    {
        private static AttemptScoringPolicy Policy(System.Action<AttemptScoringPolicy> configure = null)
        {
            var p = ScriptableObject.CreateInstance<AttemptScoringPolicy>();
            configure?.Invoke(p);
            return p;
        }

        private static AttemptEvent Ev(AttemptEventType type, string detail = null, float t = 0f) =>
            new AttemptEvent { type = type, detail = detail, t = t };

        private static AttemptRecord Record(AttemptMode mode, string contentRef, params AttemptEvent[] events) =>
            new AttemptRecord { attemptID = "a1", mode = mode, contentRef = contentRef, events = events.ToList() };

        [Test]
        public void CleanCompletedAssessment_Passes()
        {
            var record = Record(AttemptMode.Assessment, "A1#abc",
                Ev(AttemptEventType.Started), Ev(AttemptEventType.StepCompleted), Ev(AttemptEventType.Completed, t: 10f));

            var score = AttemptScorer.Score(record, Policy());

            Assert.IsTrue(score.passed);
            Assert.IsEmpty(score.failReasons);
            Assert.AreEqual(1f, score.overallScore);
            Assert.AreEqual(AttemptOutcome.Completed, score.outcome);
            Assert.AreEqual(10f, score.durationSeconds);
            Assert.AreEqual(1, score.stepsCompleted);
        }

        [Test]
        public void CriticalViolation_AlwaysFails_RegardlessOfOtherwisePassingScore()
        {
            var record = Record(AttemptMode.Practice, "A1#abc",
                Ev(AttemptEventType.Started), Ev(AttemptEventType.SafetyViolation, "critical"), Ev(AttemptEventType.Completed));

            var score = AttemptScorer.Score(record, Policy());

            Assert.IsFalse(score.passed);
            Assert.Contains(AttemptFailReason.CriticalSafetyViolation, score.failReasons);
            Assert.AreEqual(0f, score.accuracyScore);
            Assert.AreEqual(1, score.criticalViolations);
        }

        [Test]
        public void CriticalViolation_CanBeConfiguredToNotAutoFail()
        {
            var record = Record(AttemptMode.Practice, "A1#abc",
                Ev(AttemptEventType.Started), Ev(AttemptEventType.SafetyViolation, "critical"), Ev(AttemptEventType.Completed));

            var score = AttemptScorer.Score(record, Policy(p => p.criticalViolationAlwaysFails = false));

            Assert.IsFalse(score.failReasons.Contains(AttemptFailReason.CriticalSafetyViolation));
            // Still fails on score: a critical violation zeroes accuracy outright, which is below any normal threshold.
            Assert.Contains(AttemptFailReason.BelowPassThreshold, score.failReasons);
        }

        [Test]
        public void Warnings_DeductScore_ButDoNotAloneFailAboveThreshold()
        {
            var record = Record(AttemptMode.Practice, "A1#abc",
                Ev(AttemptEventType.Started), Ev(AttemptEventType.SafetyViolation, "warning"), Ev(AttemptEventType.Completed));

            var score = AttemptScorer.Score(record, Policy(p => { p.warningPenalty = 0.1f; p.passThreshold = 0.5f; }));

            Assert.AreEqual(0.9f, score.overallScore, 1e-4f);
            Assert.IsTrue(score.passed);
            Assert.AreEqual(1, score.warnings);
        }

        [Test]
        public void Abandoned_AlwaysFails()
        {
            var record = Record(AttemptMode.Practice, "A1#abc", Ev(AttemptEventType.Started), Ev(AttemptEventType.Abandoned));

            var score = AttemptScorer.Score(record, Policy());

            Assert.IsFalse(score.passed);
            Assert.Contains(AttemptFailReason.Abandoned, score.failReasons);
            Assert.AreEqual(AttemptOutcome.Abandoned, score.outcome);
        }

        [Test]
        public void InProgress_AlsoCountsAsNotCompleted()
        {
            var record = Record(AttemptMode.Practice, "A1#abc", Ev(AttemptEventType.Started));

            var score = AttemptScorer.Score(record, Policy());

            Assert.IsFalse(score.passed);
            Assert.AreEqual(AttemptOutcome.InProgress, score.outcome);
            Assert.Contains(AttemptFailReason.Abandoned, score.failReasons);
        }

        [Test]
        public void UnpinnedAssessment_AlwaysFails_ButUnpinnedPracticeIsFine()
        {
            var assessment = Record(AttemptMode.Assessment, null, Ev(AttemptEventType.Started), Ev(AttemptEventType.Completed));
            var practice = Record(AttemptMode.Practice, null, Ev(AttemptEventType.Started), Ev(AttemptEventType.Completed));

            var assessmentScore = AttemptScorer.Score(assessment, Policy());
            var practiceScore = AttemptScorer.Score(practice, Policy());

            Assert.IsFalse(assessmentScore.passed);
            Assert.Contains(AttemptFailReason.UnpinnedAssessmentContent, assessmentScore.failReasons);
            Assert.IsTrue(practiceScore.passed, "Practice mode is not assessment evidence, so pinning is not required.");
        }

        [Test]
        public void BelowThreshold_FailsOnScoreAlone()
        {
            var record = Record(AttemptMode.Practice, "A1#abc",
                Ev(AttemptEventType.Started),
                Ev(AttemptEventType.SafetyViolation, "warning"), Ev(AttemptEventType.SafetyViolation, "warning"),
                Ev(AttemptEventType.SafetyViolation, "warning"), Ev(AttemptEventType.SafetyViolation, "warning"),
                Ev(AttemptEventType.Completed));

            var score = AttemptScorer.Score(record, Policy(p => { p.warningPenalty = 0.1f; p.passThreshold = 0.75f; }));

            Assert.AreEqual(0.6f, score.overallScore, 1e-4f);
            Assert.IsFalse(score.passed);
            Assert.Contains(AttemptFailReason.BelowPassThreshold, score.failReasons);
        }

        [Test]
        public void TimeScoring_DisabledByDefault_OverallScoreIsAccuracyOnly()
        {
            // Long duration, zero violations, DEFAULT policy (expertCompletionTime = 0) — must score 100%,
            // proving a slow attempt is never penalised unless a project opts in.
            var record = Record(AttemptMode.Practice, "A1#abc",
                Ev(AttemptEventType.Started), Ev(AttemptEventType.Completed, t: 99999f));

            var score = AttemptScorer.Score(record, Policy());

            Assert.AreEqual(1f, score.timeScore, "not scored = neutral 1.0, never a penalty");
            Assert.AreEqual(1f, score.overallScore);
        }

        [Test]
        public void TimeScoring_WhenEnabled_BlendsWithAccuracy_SameCurveAsLiveScorer()
        {
            var record = Record(AttemptMode.Practice, "A1#abc",
                Ev(AttemptEventType.Started), Ev(AttemptEventType.Completed, t: 240f));   // 2x the 120s benchmark below

            var score = AttemptScorer.Score(record, Policy(p => { p.expertCompletionTime = 120f; p.accuracyWeight = 0.5f; p.timeWeight = 0.5f; }));

            Assert.AreEqual(0.5f, score.timeScore, 1e-4f, "1.0 at expert time, decaying to 0 at 3x — 2x is the midpoint, 0.5");
            Assert.AreEqual(1f, score.accuracyScore);
            Assert.AreEqual(0.75f, score.overallScore, 1e-4f, "0.5*0.5 (time) + 1.0*0.5 (accuracy)");
        }

        [Test]
        public void TimeScoring_CriticalViolation_StillZeroesOverallScore_RegardlessOfTime()
        {
            var record = Record(AttemptMode.Practice, "A1#abc",
                Ev(AttemptEventType.Started), Ev(AttemptEventType.SafetyViolation, "critical"), Ev(AttemptEventType.Completed, t: 1f));

            // Fast completion (would score well on time alone) must not dilute a critical violation's 0.
            var score = AttemptScorer.Score(record, Policy(p => { p.expertCompletionTime = 120f; p.accuracyWeight = 0.5f; p.timeWeight = 0.5f; }));

            Assert.AreEqual(0f, score.overallScore);
            Assert.IsFalse(score.passed);
        }

        [Test]
        public void NullRecord_ScoresAsFailed_WithoutThrowing()
        {
            AttemptScore score = null;
            Assert.DoesNotThrow(() => score = AttemptScorer.Score(null, Policy()));
            Assert.IsFalse(score.passed);
            Assert.IsNotEmpty(score.notes);
        }

        [Test]
        public void DefaultPolicy_UsedWhenNoneGiven_AndIsConsistentAcrossCalls()
        {
            var record = Record(AttemptMode.Practice, "A1#abc", Ev(AttemptEventType.Started), Ev(AttemptEventType.Completed));
            var a = AttemptScorer.Score(record);
            var b = AttemptScorer.Score(record);
            Assert.AreEqual(a.passed, b.passed);
            Assert.AreEqual(a.overallScore, b.overallScore);
        }
    }
}
