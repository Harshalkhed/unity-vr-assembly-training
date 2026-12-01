using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using VRAssemblySDK;
using VRAssemblySDK.Core;
using VRAssemblySDK.Interfaces;
using VRAssemblySDK.Validation;

namespace VRAssemblySDK.Tests
{
    /// <summary>
    /// The generalised step model (STEP_MODEL_GENERALIZATION_PLAN.md stages 1-3): Operate/UseTool/Inspect/Confirm
    /// via ReportAction, Wait via the session clock, validator rules, and PartPlacement staying byte-identical.
    /// </summary>
    public class ReportActionTests
    {
        private readonly System.Collections.Generic.List<Object> _cleanup = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup) if (o != null) Object.DestroyImmediate(o);
            _cleanup.Clear();
        }

        private T Track<T>(T o) where T : Object { _cleanup.Add(o); return o; }

        private AssemblySessionManager Build(params AssemblyStepData[] steps)
        {
            var def = Track(ScriptableObject.CreateInstance<AssemblyDefinition>());
            def.assemblyID = "A1"; def.mode = AssemblyMode.Ordered;
            foreach (var s in steps)
            {
                def.steps.Add(s);
                // Auto-register any gate a step requires so these tests are about ReportAction/Wait, not gate-catalog bookkeeping.
                foreach (var gateID in s.requiredGateIDs ?? new System.Collections.Generic.List<string>())
                    if (!def.safetyGates.Exists(g => g.gateID == gateID))
                        def.safetyGates.Add(new VRAssemblySDK.Safety.SafetyGateData { gateID = gateID });
            }

            var go = Track(new GameObject("Session"));
            var session = go.AddComponent<AssemblySessionManager>();
            var flags = BindingFlags.NonPublic | BindingFlags.Instance;
            typeof(AssemblySessionManager).GetField("_definition", flags).SetValue(session, def);
            typeof(AssemblySessionManager).GetMethod("Awake", flags).Invoke(session, null);
            session.BeginSession();
            return session;
        }

        private static AssemblySessionManager.ActionReport Report(string target, float value, string actionID = "src") =>
            new AssemblySessionManager.ActionReport(actionID, target, value);

        // ── Operate / Inspect / Confirm (overwrite semantics) ──────────────

        [Test]
        public void Operate_AtLeast_CompletesOnceThresholdReached()
        {
            var session = Build(new AssemblyStepData
            {
                stepIndex = 0, stepKind = StepKind.Operate,
                criterion = new ActionCriterion { targetID = "Valve", comparison = Comparison.AtLeast, requiredValue = 90f },
            });
            bool completed = false;
            session.OnStepAdvanced += (_, _, isLast) => completed = isLast;

            session.ReportAction(Report("Valve", 40f));
            Assert.IsFalse(completed, "below threshold");

            session.ReportAction(Report("Valve", 90f));
            Assert.IsTrue(completed, "at threshold");
        }

        [Test]
        public void Operate_LatestReportOverwrites_DoesNotAccumulate()
        {
            var session = Build(new AssemblyStepData
            {
                stepIndex = 0, stepKind = StepKind.Confirm,
                criterion = new ActionCriterion { targetID = "Check", comparison = Comparison.AtLeast, requiredValue = 1f },
            });
            session.ReportAction(Report("Check", 0.5f));
            session.ReportAction(Report("Check", 0.5f));   // would sum to 1.0 if accumulating — must not
            Assert.IsFalse(session.IsComplete, "overwrite semantics: second 0.5 replaces the first, does not add to it");

            session.ReportAction(Report("Check", 1f));
            Assert.IsTrue(session.IsComplete);
        }

        [Test]
        public void UseTool_AccumulateFlag_SumsAcrossReports()
        {
            var session = Build(new AssemblyStepData
            {
                stepIndex = 0, stepKind = StepKind.UseTool, requiredTools = { "Wrench" },
                criterion = new ActionCriterion { targetID = "Bolt", comparison = Comparison.AtLeast, requiredValue = 3f, accumulate = true },
            });
            session.ReportAction(Report("Bolt", 1f, "Wrench"));
            session.ReportAction(Report("Bolt", 1f, "Wrench"));
            Assert.IsFalse(session.IsComplete, "2 turns so far");

            session.ReportAction(Report("Bolt", 1f, "Wrench"));
            Assert.IsTrue(session.IsComplete, "3rd turn reaches the threshold");
        }

        [Test]
        public void InRange_SatisfiedOnlyWithinBounds()
        {
            var session = Build(new AssemblyStepData
            {
                stepIndex = 0, stepKind = StepKind.Operate,
                criterion = new ActionCriterion { targetID = "Dial", comparison = Comparison.InRange, requiredValue = 10f, requiredValueMax = 20f },
            });
            session.ReportAction(Report("Dial", 5f));
            Assert.IsFalse(session.IsComplete, "below range");

            session.ReportAction(Report("Dial", 25f));
            Assert.IsFalse(session.IsComplete, "above range");

            session.ReportAction(Report("Dial", 15f));
            Assert.IsTrue(session.IsComplete, "inside range");
        }

        // ── Reports that must be ignored ───────────────────────────────────

        [Test]
        public void ReportAction_WrongTarget_IsIgnored()
        {
            var session = Build(new AssemblyStepData
            {
                stepIndex = 0, stepKind = StepKind.Operate,
                criterion = new ActionCriterion { targetID = "Valve", comparison = Comparison.AtLeast, requiredValue = 1f },
            });
            session.ReportAction(Report("SomethingElse", 100f));
            Assert.IsFalse(session.IsComplete);
        }

        [Test]
        public void ReportAction_DuringPartPlacementStep_IsIgnored()
        {
            var def = Track(ScriptableObject.CreateInstance<AssemblyDefinition>());
            def.assemblyID = "A1"; def.mode = AssemblyMode.Ordered;
            def.parts.Add(Track(ScriptableObject.CreateInstance<AssemblyPartData>()));
            def.parts[0].partID = "Bolt";
            def.steps.Add(new AssemblyStepData { stepIndex = 0, requiredPartIDs = { "Bolt" } });   // default PartPlacement

            var go = Track(new GameObject("Session"));
            var session = go.AddComponent<AssemblySessionManager>();
            var flags = BindingFlags.NonPublic | BindingFlags.Instance;
            typeof(AssemblySessionManager).GetField("_definition", flags).SetValue(session, def);
            typeof(AssemblySessionManager).GetMethod("Awake", flags).Invoke(session, null);
            session.BeginSession();

            bool reported = false;
            session.OnActionReported += (_, _, _) => reported = true;
            session.ReportAction(Report("Bolt", 1f));

            Assert.IsFalse(reported, "a PartPlacement step has no criterion to report against");
            Assert.IsFalse(session.IsComplete);
        }

        [Test]
        public void ReportAction_BlockedBySafetyGate_IsIgnored_ThenAcceptedOnceConfirmed()
        {
            var session = Build(new AssemblyStepData
            {
                stepIndex = 0, stepKind = StepKind.Operate, requiredGateIDs = { "GATE-PPE" },
                criterion = new ActionCriterion { targetID = "Valve", comparison = Comparison.AtLeast, requiredValue = 1f },
            });
            session.ReportAction(Report("Valve", 1f));
            Assert.IsFalse(session.IsComplete, "gate not confirmed yet");

            session.ConfirmGate("GATE-PPE");
            session.ReportAction(Report("Valve", 1f));
            Assert.IsTrue(session.IsComplete);
        }

        // ── Wait ────────────────────────────────────────────────────────────

        [Test]
        public void Wait_DoesNotCompleteBeforeItsDuration_ThenDoes()
        {
            var session = Build(new AssemblyStepData { stepIndex = 0, stepKind = StepKind.Wait, waitSeconds = 5f });

            SetElapsed(session, 4.9f);
            Assert.IsFalse(Tick(session), "not yet");

            SetElapsed(session, 5f);
            Assert.IsTrue(Tick(session), "duration reached");
        }

        [Test]
        public void Wait_MeasuresFromWhenTheStepBecameCurrent_NotSessionStart()
        {
            // First step: an instant Confirm. Second: Wait 5s. The wait must count from when IT became current.
            var session = Build(
                new AssemblyStepData { stepIndex = 0, stepKind = StepKind.Confirm, criterion = new ActionCriterion { targetID = "Go", requiredValue = 1f } },
                new AssemblyStepData { stepIndex = 1, stepKind = StepKind.Wait, waitSeconds = 5f });

            SetElapsed(session, 100f);   // lots of session time already elapsed before the Wait step is even reached
            session.ReportAction(Report("Go", 1f));   // completes step 0, step 1 (Wait) becomes current at t=100

            SetElapsed(session, 104f);
            Assert.IsFalse(Tick(session), "only 4s since the Wait step became current");

            SetElapsed(session, 105f);
            Assert.IsTrue(Tick(session));
        }

        private static void SetElapsed(AssemblySessionManager session, float seconds) =>
            typeof(AssemblySessionManager).GetField("_elapsedSeconds", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(session, seconds);

        private static bool Tick(AssemblySessionManager session)
        {
            // Update() is private and Time.deltaTime can't be driven in an edit-mode test; invoke the same
            // Wait check Update() performs, directly, after SetElapsed has moved the clock.
            typeof(AssemblySessionManager).GetMethod("TryAdvanceStep", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(session, null);
            return session.IsComplete;
        }

        // ── Validator ───────────────────────────────────────────────────────

        [Test]
        public void Validator_RequiresCriterion_ForNonPartPlacementNonWaitKinds()
        {
            var def = Track(ScriptableObject.CreateInstance<AssemblyDefinition>());
            def.assemblyID = "A1"; def.mode = AssemblyMode.Ordered;
            def.steps.Add(new AssemblyStepData { stepIndex = 0, stepKind = StepKind.Inspect });   // no criterion

            var result = AssemblyDefinitionValidator.Validate(def);
            Assert.IsTrue(result.Issues.Exists(i => i.Message.Contains("has no criterion")));
            Assert.IsFalse(result.IsValid);
        }

        [Test]
        public void Validator_RequiresTargetID_OnCriterion()
        {
            var def = Track(ScriptableObject.CreateInstance<AssemblyDefinition>());
            def.assemblyID = "A1";
            def.steps.Add(new AssemblyStepData { stepIndex = 0, stepKind = StepKind.Operate, criterion = new ActionCriterion() });

            var result = AssemblyDefinitionValidator.Validate(def);
            Assert.IsTrue(result.Issues.Exists(i => i.Message.Contains("no targetID")));
        }

        [Test]
        public void Validator_RequiresValidInRangeBounds()
        {
            var def = Track(ScriptableObject.CreateInstance<AssemblyDefinition>());
            def.assemblyID = "A1";
            def.steps.Add(new AssemblyStepData
            {
                stepIndex = 0, stepKind = StepKind.Operate,
                criterion = new ActionCriterion { targetID = "X", comparison = Comparison.InRange, requiredValue = 10f, requiredValueMax = 5f },
            });

            var result = AssemblyDefinitionValidator.Validate(def);
            Assert.IsTrue(result.Issues.Exists(i => i.Message.Contains("InRange criterion needs requiredValueMax")));
        }

        [Test]
        public void Validator_RequiresPositiveWaitSeconds()
        {
            var def = Track(ScriptableObject.CreateInstance<AssemblyDefinition>());
            def.assemblyID = "A1";
            def.steps.Add(new AssemblyStepData { stepIndex = 0, stepKind = StepKind.Wait, waitSeconds = 0f });

            var result = AssemblyDefinitionValidator.Validate(def);
            Assert.IsTrue(result.Issues.Exists(i => i.Message.Contains("would complete instantly or never")));
        }

        [Test]
        public void Validator_WarnsOnCriterionOnPartPlacementOrWait_ButStaysValid()
        {
            var def = Track(ScriptableObject.CreateInstance<AssemblyDefinition>());
            def.assemblyID = "A1";
            def.steps.Add(new AssemblyStepData { stepIndex = 0, criterion = new ActionCriterion { targetID = "X" } });   // PartPlacement + criterion

            var result = AssemblyDefinitionValidator.Validate(def);
            Assert.IsTrue(result.Issues.Exists(i => i.Severity == ValidationSeverity.Warning && i.Message.Contains("PartPlacement but has a criterion")));
            Assert.IsTrue(result.IsValid, "a stray criterion on a PartPlacement step is a warning, not an error");
        }

        [Test]
        public void ExistingPartPlacementStep_ValidatesIdenticallyToBeforeThisFeature()
        {
            var def = Track(ScriptableObject.CreateInstance<AssemblyDefinition>());
            def.assemblyID = "A1"; def.mode = AssemblyMode.Ordered;
            def.parts.Add(Track(ScriptableObject.CreateInstance<AssemblyPartData>())); def.parts[0].partID = "Bolt";
            def.steps.Add(new AssemblyStepData { stepIndex = 0, title = "Install bolt", requiredPartIDs = { "Bolt" } });   // stepKind defaults to PartPlacement

            var result = AssemblyDefinitionValidator.Validate(def);
            Assert.IsTrue(result.IsValid);
            Assert.IsEmpty(result.Issues);
        }
    }
}
