using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using VRAssemblySDK;
using VRAssemblySDK.Core;
using VRAssemblySDK.Diagnostics;
using VRAssemblySDK.Interfaces;
using VRAssemblySDK.Sop;
using VRAssemblySDK.UI.ProcedureBoard;
using VRAssemblySDK.Validation;

namespace VRAssemblySDK.Tests
{
    /// <summary>
    /// The SOP is the head of the traceability chain (SOP step → learning objective → simulation action → …).
    /// These tests pin the data model rules, the simulation-vs-SOP drift checks, auto-linking, and the board's
    /// use of SOP content.
    /// </summary>
    public class SopTests
    {
        private readonly List<Object> _cleanup = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup) if (o != null) Object.DestroyImmediate(o);
            _cleanup.Clear();
        }

        private T Track<T>(T o) where T : Object { _cleanup.Add(o); return o; }

        private SopDefinition Sample() => Track(SopSamples.AirFilter());

        /// <summary>An assembly whose six steps match the sample SOP's simulated steps (Remove ×3, Install ×3).</summary>
        private AssemblyDefinition MatchingAssembly()
        {
            var def = Track(ScriptableObject.CreateInstance<AssemblyDefinition>());
            def.assemblyID = "Assembly_001";
            def.mode = AssemblyMode.Ordered;
            def.parts = new List<AssemblyPartData>();
            foreach (var id in new[] { "Bolt", "Cover", SopSamples.FilterPartID })
            {
                var p = Track(ScriptableObject.CreateInstance<AssemblyPartData>()); p.partID = id; p.displayName = id;
                def.parts.Add(p);
            }
            AssemblyStepData S(StepAction a, string part) => new AssemblyStepData { action = a, requiredPartIDs = new List<string> { part }, instruction = a + " " + part };
            def.steps = new List<AssemblyStepData>
            {
                S(StepAction.Remove, "Bolt"), S(StepAction.Remove, "Cover"), S(StepAction.Remove, SopSamples.FilterPartID),
                S(StepAction.Install, SopSamples.FilterPartID), S(StepAction.Install, "Cover"), S(StepAction.Install, "Bolt")
            };
            for (int i = 0; i < def.steps.Count; i++) def.steps[i].stepIndex = i;
            return def;
        }

        private static IEnumerable<string> Msgs(IEnumerable<ValidationIssue> issues, ValidationSeverity sev) =>
            issues.Where(i => i.Severity == sev).Select(i => i.Message);

        // ── The sample SOP ────────────────────────────────────────────────

        [Test]
        public void SampleSop_IsInternallyConsistent_WithOnlyTheDraftNotice()
        {
            var issues = SopValidator.Validate(Sample());

            Assert.IsEmpty(Msgs(issues, ValidationSeverity.Error).ToList(), string.Join("; ", Msgs(issues, ValidationSeverity.Error)));
            Assert.IsEmpty(Msgs(issues, ValidationSeverity.Warning).ToList(), string.Join("; ", Msgs(issues, ValidationSeverity.Warning)));
            var info = Msgs(issues, ValidationSeverity.Info).ToList();
            Assert.IsTrue(info.Any(m => m.Contains("DRAFT")), "The draft notice is present.");
            Assert.IsTrue(info.Any(m => m.Contains("unresolved [SME] placeholder")), "The placeholders awaiting an SME are listed.");
            Assert.AreEqual(2, info.Count);
        }

        [Test]
        public void SampleSop_HasTheExpectedShape()
        {
            var sop = Sample();

            Assert.AreEqual("SOP-AF-001 r0.1", sop.VersionLabel);
            Assert.AreEqual(11, sop.steps.Count);
            Assert.AreEqual(6, sop.steps.Count(s => s.coverage == SimulationCoverage.Simulated));
            Assert.IsTrue(sop.steps.Where(s => s.isSafetyGate).All(s => s.isCritical), "Every safety gate is critical.");
            Assert.AreEqual(HazardSeverity.Critical, sop.hazards.Single(h => h.hazardID == "HAZ-01").severity);
        }

        // ── SOP rules ─────────────────────────────────────────────────────

        [Test]
        public void NullSop_IsAnError()
        {
            Assert.AreEqual(1, Msgs(SopValidator.Validate(null), ValidationSeverity.Error).Count());
        }

        [Test]
        public void DuplicateIds_AreErrors_ForEveryCollection()
        {
            var sop = Sample();
            sop.steps[1].stepID = sop.steps[0].stepID;
            sop.hazards[1].hazardID = sop.hazards[0].hazardID;
            sop.objectives[1].objectiveID = sop.objectives[0].objectiveID;

            var errors = Msgs(SopValidator.Validate(sop), ValidationSeverity.Error).ToList();

            Assert.IsTrue(errors.Any(m => m.Contains("duplicate step ID")));
            Assert.IsTrue(errors.Any(m => m.Contains("duplicate hazard ID")));
            Assert.IsTrue(errors.Any(m => m.Contains("duplicate learning objective ID")));
        }

        [Test]
        public void UnknownReferences_AreErrors()
        {
            var sop = Sample();
            var step = sop.steps[3];
            step.hazardIDs.Add("HAZ-99"); step.ppeIDs.Add("PPE-99"); step.toolIDs.Add("TOOL-99"); step.objectiveIDs.Add("LO-99");

            var errors = string.Join("\n", Msgs(SopValidator.Validate(sop), ValidationSeverity.Error));

            foreach (var id in new[] { "HAZ-99", "PPE-99", "TOOL-99", "LO-99" })
                StringAssert.Contains(id, errors);
        }

        [Test]
        public void ObjectiveNoStepTeaches_IsACoverageError()
        {
            var sop = Sample();
            sop.objectives.Add(new SopLearningObjective { objectiveID = "LO-9", statement = "Orphan", observableBehaviours = new List<string> { "x" } });

            var errors = Msgs(SopValidator.Validate(sop), ValidationSeverity.Error).ToList();

            Assert.IsTrue(errors.Any(m => m.Contains("LO-9") && m.Contains("coverage gap")));
        }

        [Test]
        public void SeriousHazard_NeedsAControlStep_AndCriticalOnesAGate()
        {
            var sop = Sample();
            sop.hazards.Add(new SopHazard { hazardID = "HAZ-07", description = "x", severity = HazardSeverity.High, control = "words only" });
            sop.hazards.Add(new SopHazard { hazardID = "HAZ-08", description = "y", severity = HazardSeverity.Critical, controlStepIDs = new List<string> { "SOP-05" } });
            sop.steps[4].hazardIDs.AddRange(new[] { "HAZ-07", "HAZ-08" });   // referenced, so only the control rules fire

            var issues = SopValidator.Validate(sop);

            Assert.IsTrue(Msgs(issues, ValidationSeverity.Error).Any(m => m.Contains("HAZ-07") && m.Contains("no control step")));
            Assert.IsTrue(Msgs(issues, ValidationSeverity.Warning).Any(m => m.Contains("HAZ-08") && m.Contains("not a safety gate")));
        }

        [Test]
        public void ApprovedSop_CannotStillContainSmePlaceholders()
        {
            var sop = Sample();
            sop.status = SopStatus.Approved; sop.approver = "A. Approver"; sop.effectiveDate = "2026-11-01";

            var errors = Msgs(SopValidator.Validate(sop), ValidationSeverity.Error).ToList();
            Assert.IsTrue(errors.Any(m => m.Contains("unresolved [SME] placeholder")), string.Join("; ", errors));

            // Resolve every placeholder (what the SME review does) and the SOP can be approved.
            sop.title = sop.title.Replace("[SME", "(ok");
            sop.owner = "J. Owner"; sop.sourceDocuments = new List<string> { "Manual 4.2" };
            sop.prerequisites = sop.prerequisites.Select(p => p.Replace("[SME", "(ok")).ToList();
            foreach (var p in sop.ppe) p.name = p.name.Replace("[SME", "(ok");
            foreach (var t in sop.tools) t.specification = t.specification.Replace("[SME", "(ok");
            foreach (var s in sop.steps) { s.expectedOutcome = s.expectedOutcome.Replace("[SME", "(ok"); }
            Assert.IsEmpty(Msgs(SopValidator.Validate(sop), ValidationSeverity.Error).ToList(),
                string.Join("; ", Msgs(SopValidator.Validate(sop), ValidationSeverity.Error)));
        }

        [Test]
        public void ApprovedSop_NeedsApproverAndEffectiveDate()
        {
            var sop = Sample();
            sop.status = SopStatus.Approved;

            var errors = Msgs(SopValidator.Validate(sop), ValidationSeverity.Error).ToList();
            Assert.IsTrue(errors.Any(m => m.Contains("no approver")));
            Assert.IsTrue(errors.Any(m => m.Contains("no effective date")));

            sop.approver = "A. Approver"; sop.effectiveDate = "2026-11-01";
            var remaining = Msgs(SopValidator.Validate(sop), ValidationSeverity.Error).Where(m => !m.Contains("placeholder")).ToList();
            Assert.IsEmpty(remaining, "Approver and date are now present (placeholders are covered by their own test): " + string.Join("; ", remaining));
        }

        [Test]
        public void EmptySteps_AndMissingRevision_AreErrors()
        {
            var sop = Sample();
            sop.revision = "";
            Assert.IsTrue(Msgs(SopValidator.Validate(sop), ValidationSeverity.Error).Any(m => m.Contains("no revision")));

            sop.steps.Clear();
            Assert.IsTrue(Msgs(SopValidator.Validate(sop), ValidationSeverity.Error).Any(m => m.Contains("no steps")));
        }

        [Test]
        public void HazardNoStepShows_IsAWarning()
        {
            var sop = Sample();
            sop.hazards.Add(new SopHazard { hazardID = "HAZ-10", severity = HazardSeverity.Low, control = "ok" });

            Assert.IsTrue(Msgs(SopValidator.Validate(sop), ValidationSeverity.Warning).Any(m => m.Contains("HAZ-10") && m.Contains("never shown")));
        }

        // ── Simulation against the SOP ────────────────────────────────────

        [Test]
        public void AutoLink_LinksTheSixSimulatedSteps_InOrder()
        {
            var def = MatchingAssembly();
            var sop = Sample();

            var report = SopLinker.AutoLink(def, sop);

            Assert.AreSame(sop, def.sop);
            CollectionAssert.AreEqual(new[] { "SOP-04", "SOP-05", "SOP-06", "SOP-08", "SOP-09", "SOP-10" }, def.steps.Select(s => s.sopStepID).ToArray());
            Assert.AreEqual(6, report.Linked.Count);
            Assert.IsTrue(report.Complete);
        }

        [Test]
        public void MatchingAssembly_HasNoTraceabilityFindings()
        {
            var def = MatchingAssembly();
            SopLinker.AutoLink(def, Sample());

            var issues = SopValidator.ValidateTraceability(def);

            Assert.IsEmpty(issues.Select(i => i.Message).ToList(), string.Join("; ", issues.Select(i => i.Message)));
        }

        [Test]
        public void AutoLink_DoesNotOverwriteExistingLinks_UnlessAsked()
        {
            var def = MatchingAssembly();
            def.steps[0].sopStepID = "SOP-05";   // deliberately odd, but the author's decision

            SopLinker.AutoLink(def, Sample(), overwriteExisting: false);
            Assert.AreEqual("SOP-05", def.steps[0].sopStepID);

            SopLinker.AutoLink(def, Sample(), overwriteExisting: true);
            Assert.AreEqual("SOP-04", def.steps[0].sopStepID);
        }

        [Test]
        public void AutoLink_MatchesPartSetsRegardlessOfOrder_AndReportsWhatItCouldNot()
        {
            var def = MatchingAssembly();
            def.steps.RemoveAt(2);                              // the filter-removal step is missing from the simulation
            var sop = Sample();

            var report = SopLinker.AutoLink(def, sop);

            CollectionAssert.Contains(report.UnlinkedSopSteps, "SOP-06");
            Assert.IsFalse(report.Complete);
        }

        [Test]
        public void SimulationDrift_ActionChanged_IsAnError()
        {
            var def = MatchingAssembly();
            SopLinker.AutoLink(def, Sample());
            def.steps[0].action = StepAction.Install;            // SOP-04 says Remove

            var errors = Msgs(SopValidator.ValidateTraceability(def), ValidationSeverity.Error).ToList();

            Assert.IsTrue(errors.Any(m => m.Contains("SOP-04") && m.Contains("drifted")), string.Join("; ", errors));
        }

        [Test]
        public void SimulationDrift_PartsChanged_IsAnError()
        {
            var def = MatchingAssembly();
            SopLinker.AutoLink(def, Sample());
            def.steps[1].requiredPartIDs = new List<string> { "Bolt" };   // SOP-05 expects Cover

            var errors = Msgs(SopValidator.ValidateTraceability(def), ValidationSeverity.Error).ToList();

            Assert.IsTrue(errors.Any(m => m.Contains("SOP-05") && m.Contains("expects [Cover]")), string.Join("; ", errors));
        }

        [Test]
        public void SimulatedSopStepWithNoSimulationStep_IsAnError()
        {
            var def = MatchingAssembly();
            SopLinker.AutoLink(def, Sample());
            def.steps.RemoveAt(5);                                // nothing implements SOP-10 any more

            var errors = Msgs(SopValidator.ValidateTraceability(def), ValidationSeverity.Error).ToList();

            Assert.IsTrue(errors.Any(m => m.Contains("SOP-10") && m.Contains("no simulation step links")), string.Join("; ", errors));
        }

        [Test]
        public void UnlinkedSimulationStep_IsAWarning_AndUnknownLinkIsAnError()
        {
            var def = MatchingAssembly();
            SopLinker.AutoLink(def, Sample());
            def.steps[2].sopStepID = "";
            def.steps[3].sopStepID = "SOP-77";

            var issues = SopValidator.ValidateTraceability(def);

            Assert.IsTrue(Msgs(issues, ValidationSeverity.Warning).Any(m => m.Contains("simulation step 2") && m.Contains("not linked")));
            Assert.IsTrue(Msgs(issues, ValidationSeverity.Error).Any(m => m.Contains("SOP-77")));
        }

        [Test]
        public void LinksWithoutAnSop_AreAnError()
        {
            var def = MatchingAssembly();
            def.steps[0].sopStepID = "SOP-04";

            Assert.IsTrue(Msgs(SopValidator.ValidateTraceability(def), ValidationSeverity.Error).Any(m => m.Contains("no SOP assigned")));
        }

        [Test]
        public void StepsOutOfSopOrder_AreAWarning()
        {
            var def = MatchingAssembly();
            SopLinker.AutoLink(def, Sample());
            (def.steps[0].sopStepID, def.steps[1].sopStepID) = (def.steps[1].sopStepID, def.steps[0].sopStepID);   // SOP-05 before SOP-04
            (def.steps[0].requiredPartIDs, def.steps[1].requiredPartIDs) = (def.steps[1].requiredPartIDs, def.steps[0].requiredPartIDs);

            var warnings = Msgs(SopValidator.ValidateTraceability(def), ValidationSeverity.Warning).ToList();

            Assert.IsTrue(warnings.Any(m => m.Contains("orders them the other way")), string.Join("; ", warnings));
        }

        // ── Stage 4: non-PartPlacement step kinds (STEP_MODEL_GENERALIZATION_PLAN.md) ──

        private SopDefinition SimpleSop(params SopStepData[] steps)
        {
            var sop = Track(ScriptableObject.CreateInstance<SopDefinition>());
            sop.sopID = "SOP-X"; sop.revision = "0.1"; sop.title = "Test";
            sop.steps = steps.ToList();
            return sop;
        }

        private AssemblyDefinition SimpleAssembly(params AssemblyStepData[] steps)
        {
            var def = Track(ScriptableObject.CreateInstance<AssemblyDefinition>());
            def.assemblyID = "A1"; def.mode = AssemblyMode.Ordered;
            def.steps = steps.ToList();
            for (int i = 0; i < def.steps.Count; i++) def.steps[i].stepIndex = i;
            return def;
        }

        [Test]
        public void AutoLink_MatchesOperateStep_ByKindAndTarget()
        {
            var sop = SimpleSop(new SopStepData
            {
                stepID = "SOP-01", instruction = "Open the valve.", expectedOutcome = "Valve open.",
                kind = SopStepKind.Action, coverage = SimulationCoverage.Simulated,
                expectedStepKind = StepKind.Operate, expectedTargetID = "Valve",
            });
            var def = SimpleAssembly(new AssemblyStepData
            {
                stepKind = StepKind.Operate, criterion = new ActionCriterion { targetID = "Valve", requiredValue = 90f },
            });

            var report = SopLinker.AutoLink(def, sop);

            Assert.IsTrue(report.Complete, string.Join(", ", report.UnlinkedSopSteps.Concat(report.UnlinkedSimSteps.Select(i => i.ToString()))));
            Assert.AreEqual("SOP-01", def.steps[0].sopStepID);
            Assert.IsEmpty(Msgs(SopValidator.ValidateTraceability(def), ValidationSeverity.Error));
        }

        [Test]
        public void AutoLink_DoesNotMatchOperateStep_ToADifferentTarget()
        {
            var sop = SimpleSop(new SopStepData
            {
                stepID = "SOP-01", instruction = "Open the valve.", expectedOutcome = "Valve open.",
                kind = SopStepKind.Action, coverage = SimulationCoverage.Simulated,
                expectedStepKind = StepKind.Operate, expectedTargetID = "Valve",
            });
            var def = SimpleAssembly(new AssemblyStepData
            {
                stepKind = StepKind.Operate, criterion = new ActionCriterion { targetID = "Door", requiredValue = 1f },
            });

            var report = SopLinker.AutoLink(def, sop);

            Assert.IsFalse(report.Complete);
            Assert.AreEqual("SOP-01", report.UnlinkedSopSteps.Single());
        }

        [Test]
        public void Drift_SimKindChanged_IsAnError()
        {
            var sop = SimpleSop(new SopStepData
            {
                stepID = "SOP-01", instruction = "Open the valve.", expectedOutcome = "Valve open.",
                kind = SopStepKind.Action, coverage = SimulationCoverage.Simulated,
                expectedStepKind = StepKind.Operate, expectedTargetID = "Valve",
            });
            var def = SimpleAssembly(new AssemblyStepData { stepKind = StepKind.Operate, criterion = new ActionCriterion { targetID = "Valve" } });
            SopLinker.AutoLink(def, sop);
            def.steps[0].stepKind = StepKind.Inspect;   // drift: simulation changed kind after linking

            var errors = Msgs(SopValidator.ValidateTraceability(def), ValidationSeverity.Error).ToList();

            Assert.IsTrue(errors.Any(m => m.Contains("Inspect") && m.Contains("Operate") && m.Contains("drifted")), string.Join("; ", errors));
        }

        [Test]
        public void Drift_TargetChanged_IsAnError()
        {
            var sop = SimpleSop(new SopStepData
            {
                stepID = "SOP-01", instruction = "Open the valve.", expectedOutcome = "Valve open.",
                kind = SopStepKind.Action, coverage = SimulationCoverage.Simulated,
                expectedStepKind = StepKind.Operate, expectedTargetID = "Valve",
            });
            var def = SimpleAssembly(new AssemblyStepData { stepKind = StepKind.Operate, criterion = new ActionCriterion { targetID = "Valve" } });
            SopLinker.AutoLink(def, sop);
            def.steps[0].criterion.targetID = "Door";

            var errors = Msgs(SopValidator.ValidateTraceability(def), ValidationSeverity.Error).ToList();

            Assert.IsTrue(errors.Any(m => m.Contains("targets 'Door'") && m.Contains("requires 'Valve'")), string.Join("; ", errors));
        }

        [Test]
        public void Wait_MatchesByKind_AndDrift_TooShortIsAnError()
        {
            var sop = SimpleSop(new SopStepData
            {
                stepID = "SOP-01", instruction = "Let the sealant cure.", expectedOutcome = "Cured.",
                kind = SopStepKind.Action, coverage = SimulationCoverage.Simulated,
                expectedStepKind = StepKind.Wait, expectedMinWaitSeconds = 30f,
            });
            var def = SimpleAssembly(new AssemblyStepData { stepKind = StepKind.Wait, waitSeconds = 30f });

            var report = SopLinker.AutoLink(def, sop);
            Assert.IsTrue(report.Complete);
            Assert.IsEmpty(Msgs(SopValidator.ValidateTraceability(def), ValidationSeverity.Error));

            def.steps[0].waitSeconds = 10f;   // drift: simulation now waits less than the SOP requires

            var errors = Msgs(SopValidator.ValidateTraceability(def), ValidationSeverity.Error).ToList();
            Assert.IsTrue(errors.Any(m => m.Contains("waits 10") && m.Contains("at least 30")), string.Join("; ", errors));
        }

        [Test]
        public void AssemblyWithoutAnSop_HasNoTraceabilityFindings_SoExistingContentIsUnaffected()
        {
            var def = MatchingAssembly();

            Assert.IsEmpty(SopValidator.ValidateTraceability(def));
            Assert.IsEmpty(SopValidator.ValidateAll(def));
        }

        // ── Board uses SOP content ────────────────────────────────────────

        [Test]
        public void Board_FillsTitleSafetyAndToolsFromTheLinkedSopStep()
        {
            var def = MatchingAssembly();
            SopLinker.AutoLink(def, Sample());
            def.steps[0].instruction = "";   // authored content is empty → the SOP provides it

            var vms = new List<ProcedureStepViewModel>();
            ProcedureBoardViewModelFactory.Build(def, 0, false, -1, vms);

            Assert.AreEqual("Remove the retaining bolt", vms[0].Title);
            StringAssert.Contains("Remove the cover retaining bolt", vms[0].Preview);
            StringAssert.Contains("Nothing may be held or set down over the open intake.", vms[0].SafetyNote, "The step's caution is shown.");
            StringAssert.Contains("Clean around the housing", vms[0].SafetyNote, "…followed by the hazard control it references.");
            CollectionAssert.Contains(vms[0].Tools, "Socket / spanner ([SME: size])");
            StringAssert.Contains("Bolt removed and on the tray", vms[0].Detail, "Expected outcome appears behind 'more details'.");
        }

        [Test]
        public void Board_AuthoredContentWinsOverTheSop()
        {
            var def = MatchingAssembly();
            SopLinker.AutoLink(def, Sample());
            def.steps[0].title = "My own title";
            def.steps[0].safetyNote = "My own safety note";
            def.steps[0].requiredTools = new List<string> { "My wrench" };

            var vms = new List<ProcedureStepViewModel>();
            ProcedureBoardViewModelFactory.Build(def, 0, false, -1, vms);

            Assert.AreEqual("My own title", vms[0].Title);
            Assert.AreEqual("My own safety note", vms[0].SafetyNote);
            CollectionAssert.AreEqual(new[] { "My wrench" }, vms[0].Tools.ToArray());
        }

        [Test]
        public void Board_WithoutASop_BehavesExactlyAsBefore()
        {
            var def = MatchingAssembly();
            var vms = new List<ProcedureStepViewModel>();

            ProcedureBoardViewModelFactory.Build(def, 0, false, -1, vms);

            Assert.IsNull(vms[0].SafetyNote);
            Assert.AreEqual(0, vms[0].Tools.Count);
        }

        // ── Reports ───────────────────────────────────────────────────────

        [Test]
        public void Diagnostics_ShowsTheSopLinkAndTraceabilityState()
        {
            var def = MatchingAssembly();
            SopLinker.AutoLink(def, Sample());
            var session = Track(new GameObject("Session")).AddComponent<AssemblySessionManager>();
            typeof(AssemblySessionManager).GetField("_definition", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(session, def);
            typeof(AssemblySessionManager).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(session, null);

            string report = SDKDiagnostics.Build();

            StringAssert.Contains("SOP and traceability", report);
            StringAssert.Contains("SOP-AF-001 r0.1", report);
            StringAssert.Contains("6 of 6 simulation steps linked", report);
            StringAssert.Contains("SOP-04", report, "The step table has an SOP column.");
        }
    }
}
