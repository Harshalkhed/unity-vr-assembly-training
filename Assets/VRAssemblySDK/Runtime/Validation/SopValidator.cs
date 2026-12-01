using System.Collections.Generic;
using System.Linq;
using VRAssemblySDK.Interfaces;
using VRAssemblySDK.Sop;

namespace VRAssemblySDK.Validation
{
    /// <summary>
    /// Publish-time checks for the head of the traceability chain (PRD 6.1 / FR 2, 4):
    ///
    ///   <see cref="Validate(SopDefinition)"/> — is the SOP itself consistent? (IDs unique, every reference
    ///   resolves, every learning objective is taught by a step, every serious hazard has a control step,
    ///   Approved SOPs carry an approver and effective date.)
    ///
    ///   <see cref="ValidateTraceability(AssemblyDefinition)"/> — does the SIMULATION still do what the SOP says?
    ///   (every simulated SOP step has a simulation step; linked steps agree on action and parts; order matches;
    ///   unlinked simulation steps are reported.)
    ///
    /// Pure runtime-safe C#; never throws on incomplete data — imported content is often partial. Errors block
    /// publishing, warnings need a decision, info is context. Runtime session start is NOT blocked by these.
    /// </summary>
    public static class SopValidator
    {
        // ── SOP on its own ────────────────────────────────────────────────

        public static List<ValidationIssue> Validate(SopDefinition sop)
        {
            var issues = new List<ValidationIssue>();
            if (sop == null) { issues.Add(Error("SOP reference is missing (null).")); return issues; }

            string who = string.IsNullOrWhiteSpace(sop.sopID) ? sop.name : sop.sopID;

            if (string.IsNullOrWhiteSpace(sop.sopID)) issues.Add(Error($"SOP '{sop.name}' has no sopID.", sop));
            if (string.IsNullOrWhiteSpace(sop.title)) issues.Add(Warning($"{who}: no title.", sop));
            if (string.IsNullOrWhiteSpace(sop.revision)) issues.Add(Error($"{who}: no revision — attempts cannot reference an exact version.", sop));

            if (sop.status == SopStatus.Draft)
                issues.Add(Info($"{who} r{sop.revision} is a DRAFT — not approved for assessed training.", sop));
            if (sop.status == SopStatus.Approved)
            {
                if (string.IsNullOrWhiteSpace(sop.approver)) issues.Add(Error($"{who}: Approved SOP has no approver.", sop));
                if (string.IsNullOrWhiteSpace(sop.effectiveDate)) issues.Add(Error($"{who}: Approved SOP has no effective date.", sop));
                if (string.IsNullOrWhiteSpace(sop.owner)) issues.Add(Warning($"{who}: Approved SOP has no owner.", sop));
            }

            // Placeholders such as "[SME: torque]" mark values the author could not supply. They are fine in a draft and
            // must be gone before approval — otherwise an unreviewed value reaches learners.
            var placeholders = FindPlaceholders(sop);
            if (placeholders.Count > 0)
            {
                string where = string.Join(", ", placeholders.Take(3)) + (placeholders.Count > 3 ? ", …" : "");
                if (sop.status == SopStatus.Approved)
                    issues.Add(Error($"{who}: an Approved SOP still has {placeholders.Count} unresolved [SME] placeholder(s): {where}.", sop));
                else
                    issues.Add(Info($"{who}: {placeholders.Count} unresolved [SME] placeholder(s) to resolve before approval ({where}).", sop));
            }

            CheckUnique(sop.hazards, h => h?.hazardID, "hazard", who, sop, issues);
            CheckUnique(sop.ppe, p => p?.ppeID, "PPE", who, sop, issues);
            CheckUnique(sop.tools, t => t?.toolID, "tool", who, sop, issues);
            CheckUnique(sop.objectives, o => o?.objectiveID, "learning objective", who, sop, issues);
            CheckUnique(sop.steps, s => s?.stepID, "step", who, sop, issues);

            if (sop.steps == null || sop.steps.Count == 0)
            {
                issues.Add(Error($"{who}: the SOP has no steps.", sop));
                return issues;
            }

            var coveredObjectives = new HashSet<string>();
            var referencedHazards = new HashSet<string>();

            foreach (var step in sop.steps)
            {
                if (step == null) { issues.Add(Error($"{who}: a step entry is missing (null).", sop)); continue; }
                string s = $"{who} {step.stepID}";

                if (string.IsNullOrWhiteSpace(step.instruction)) issues.Add(Error($"{s}: no instruction.", sop));
                if (string.IsNullOrWhiteSpace(step.expectedOutcome)) issues.Add(Warning($"{s}: no expected outcome — nothing to assess.", sop));

                foreach (var id in step.hazardIDs ?? new List<string>())
                {
                    referencedHazards.Add(id);
                    if (!sop.TryGetHazard(id, out _)) issues.Add(Error($"{s}: references unknown hazard '{id}'.", sop));
                }
                foreach (var id in step.ppeIDs ?? new List<string>())
                    if (!sop.TryGetPpe(id, out _)) issues.Add(Error($"{s}: references unknown PPE '{id}'.", sop));
                foreach (var id in step.toolIDs ?? new List<string>())
                    if (!sop.TryGetTool(id, out _)) issues.Add(Error($"{s}: references unknown tool '{id}'.", sop));
                foreach (var id in step.objectiveIDs ?? new List<string>())
                {
                    coveredObjectives.Add(id);
                    if (!sop.TryGetObjective(id, out _)) issues.Add(Error($"{s}: references unknown learning objective '{id}'.", sop));
                }

                if (step.coverage == SimulationCoverage.Simulated && step.kind == SopStepKind.Action)
                {
                    if (step.expectedStepKind == StepKind.PartPlacement && (step.expectedPartIDs == null || step.expectedPartIDs.Count == 0))
                        issues.Add(Warning($"{s}: simulated action with no expectedPartIDs — the simulation cannot be checked against it.", sop));
                    else if (step.expectedStepKind is StepKind.Operate or StepKind.UseTool or StepKind.Inspect or StepKind.Confirm && string.IsNullOrEmpty(step.expectedTargetID))
                        issues.Add(Warning($"{s}: simulated {step.expectedStepKind} action with no expectedTargetID — any target will be accepted as a match.", sop));
                }

                if (step.isSafetyGate && !step.isCritical)
                    issues.Add(Warning($"{s}: a safety gate that is not critical — skipping it would not count as a critical error.", sop));
            }

            // Hazards: serious ones need a control step; every hazard should be used.
            foreach (var h in sop.hazards ?? new List<SopHazard>())
            {
                if (h == null) { issues.Add(Error($"{who}: a hazard entry is missing (null).", sop)); continue; }
                string hz = $"{who} {h.hazardID}";

                bool hasControlStep = h.controlStepIDs != null && h.controlStepIDs.Count > 0;
                if (h.severity >= HazardSeverity.High && !hasControlStep)
                    issues.Add(Error($"{hz}: a {h.severity} hazard with no control step.", sop));
                else if (!hasControlStep && string.IsNullOrWhiteSpace(h.control))
                    issues.Add(Warning($"{hz}: no control described.", sop));

                foreach (var id in h.controlStepIDs ?? new List<string>())
                    if (!sop.TryGetStep(id, out _)) issues.Add(Error($"{hz}: control step '{id}' does not exist.", sop));

                if (h.severity == HazardSeverity.Critical && hasControlStep &&
                    !h.controlStepIDs.Any(id => sop.TryGetStep(id, out var cs) && cs.isSafetyGate))
                    issues.Add(Warning($"{hz}: a Critical hazard whose control is not a safety gate.", sop));

                if (!string.IsNullOrEmpty(h.hazardID) && !referencedHazards.Contains(h.hazardID))
                    issues.Add(Warning($"{hz}: not referenced by any step, so it is never shown to the learner.", sop));
            }

            // Objectives: taught by a step, and assessable.
            foreach (var o in sop.objectives ?? new List<SopLearningObjective>())
            {
                if (o == null) { issues.Add(Error($"{who}: an objective entry is missing (null).", sop)); continue; }
                string ob = $"{who} {o.objectiveID}";

                if (!coveredObjectives.Contains(o.objectiveID))
                    issues.Add(Error($"{ob}: no step teaches this objective (coverage gap).", sop));
                if (o.observableBehaviours == null || o.observableBehaviours.Count == 0)
                    issues.Add(Warning($"{ob}: no observable behaviours — it cannot be assessed.", sop));
            }

            if (sop.objectives == null || sop.objectives.Count == 0)
                issues.Add(Warning($"{who}: no learning objectives defined.", sop));

            return issues;
        }

        // ── Simulation against the SOP ────────────────────────────────────

        public static List<ValidationIssue> ValidateTraceability(AssemblyDefinition def)
        {
            var issues = new List<ValidationIssue>();
            if (def == null) return issues;

            var sop = def.sop;
            if (sop == null)
            {
                bool anyLink = def.steps != null && def.steps.Any(s => s != null && !string.IsNullOrWhiteSpace(s.sopStepID));
                if (anyLink) issues.Add(Error($"Assembly '{def.name}' has steps linked to SOP step IDs but no SOP assigned.", def));
                return issues;
            }

            string who = $"{def.name} ↔ {sop.VersionLabel}";
            var linkedSopSteps = new HashSet<string>();
            var linkedOrder = new List<(int simIndex, int sopIndex, string sopStepID)>();

            for (int i = 0; i < (def.steps?.Count ?? 0); i++)
            {
                var sim = def.steps[i];
                if (sim == null) continue;
                string label = $"simulation step {i}";

                if (string.IsNullOrWhiteSpace(sim.sopStepID))
                {
                    issues.Add(Warning($"{who}: {label} is not linked to any SOP step — it has no SOP basis or assessment trail.", def));
                    continue;
                }

                if (!sop.TryGetStep(sim.sopStepID, out var sopStep))
                {
                    issues.Add(Error($"{who}: {label} links to '{sim.sopStepID}', which is not a step of {sop.VersionLabel}.", def));
                    continue;
                }

                linkedSopSteps.Add(sopStep.stepID);
                linkedOrder.Add((i, sop.IndexOfStep(sopStep.stepID), sopStep.stepID));

                if (sopStep.coverage == SimulationCoverage.NotSimulated)
                    issues.Add(Warning($"{who}: {label} links to {sopStep.stepID}, which the SOP marks as not simulated.", def));

                if (sopStep.coverage == SimulationCoverage.Simulated && sopStep.kind == SopStepKind.Action)
                    CheckDrift(sim, sopStep, label, who, def, issues);
            }

            // Every step the SOP says is simulated must be present in the simulation.
            foreach (var s in sop.steps ?? new List<SopStepData>())
                if (s != null && s.coverage == SimulationCoverage.Simulated && !linkedSopSteps.Contains(s.stepID))
                    issues.Add(Error($"{who}: SOP step {s.stepID} ('{s.title}') is marked simulated but no simulation step links to it.", def));

            // Order: linked simulation steps must follow the SOP's order.
            for (int k = 1; k < linkedOrder.Count; k++)
                if (linkedOrder[k].sopIndex < linkedOrder[k - 1].sopIndex)
                    issues.Add(Warning($"{who}: simulation step {linkedOrder[k].simIndex} ({linkedOrder[k].sopStepID}) comes after " +
                                       $"step {linkedOrder[k - 1].simIndex} ({linkedOrder[k - 1].sopStepID}) but the SOP orders them the other way.", def));

            return issues;
        }

        /// <summary>Does the linked simulation step still do what the SOP step expects of it? (STEP_MODEL_GENERALIZATION_PLAN.md stage 4)</summary>
        private static void CheckDrift(AssemblyStepData sim, SopStepData sopStep, string label, string who, AssemblyDefinition def, List<ValidationIssue> issues)
        {
            if (sopStep.expectedStepKind == StepKind.PartPlacement)
            {
                if (sim.stepKind != StepKind.PartPlacement)
                    issues.Add(Error($"{who}: {label} is {sim.stepKind} but {sopStep.stepID} expects PartPlacement " +
                                     "(the simulation has drifted from the SOP).", def));
                else if (sim.action != sopStep.expectedAction)
                    issues.Add(Error($"{who}: {label} does '{sim.action}' but {sopStep.stepID} requires '{sopStep.expectedAction}' " +
                                     "(the simulation has drifted from the SOP).", def));

                if (!SameSet(sopStep.expectedPartIDs, sim.requiredPartIDs))
                    issues.Add(Error($"{who}: {label} acts on [{string.Join(", ", sim.requiredPartIDs ?? new List<string>())}] but " +
                                     $"{sopStep.stepID} expects [{string.Join(", ", sopStep.expectedPartIDs ?? new List<string>())}].", def));
                return;
            }

            if (sim.stepKind != sopStep.expectedStepKind)
            {
                issues.Add(Error($"{who}: {label} is {sim.stepKind} but {sopStep.stepID} requires '{sopStep.expectedStepKind}' " +
                                 "(the simulation has drifted from the SOP).", def));
                return;   // kind mismatch makes the checks below meaningless (e.g. a PartPlacement step has no criterion)
            }

            if (sopStep.expectedStepKind == StepKind.Wait)
            {
                if (sim.waitSeconds < sopStep.expectedMinWaitSeconds)
                    issues.Add(Error($"{who}: {label} waits {sim.waitSeconds}s but {sopStep.stepID} requires at least " +
                                     $"{sopStep.expectedMinWaitSeconds}s.", def));
                return;
            }

            if (!string.IsNullOrEmpty(sopStep.expectedTargetID) && sim.criterion?.targetID != sopStep.expectedTargetID)
                issues.Add(Error($"{who}: {label} targets '{sim.criterion?.targetID}' but {sopStep.stepID} requires '{sopStep.expectedTargetID}'.", def));
        }

        /// <summary>One-shot summary used by reports: SOP errors/warnings plus traceability findings.</summary>
        public static List<ValidationIssue> ValidateAll(AssemblyDefinition def)
        {
            var all = new List<ValidationIssue>();
            if (def == null) return all;
            if (def.sop != null) all.AddRange(Validate(def.sop));
            all.AddRange(ValidateTraceability(def));
            return all;
        }

        // ── Helpers ───────────────────────────────────────────────────────

        /// <summary>Lists every text field still containing an "[SME" placeholder, as "SOP-04 instruction"-style locations.</summary>
        private static List<string> FindPlaceholders(SopDefinition sop)
        {
            var found = new List<string>();
            void Check(string where, string value)
            {
                if (!string.IsNullOrEmpty(value) && value.Contains("[SME")) found.Add(where);
            }

            Check("title", sop.title); Check("owner", sop.owner); Check("approver", sop.approver);
            Check("effective date", sop.effectiveDate); Check("purpose", sop.purpose); Check("scope", sop.scope);
            foreach (var d in sop.sourceDocuments ?? new List<string>()) Check("source documents", d);
            foreach (var p in sop.prerequisites ?? new List<string>()) Check("prerequisites", p);
            foreach (var p in sop.ppe ?? new List<SopPpe>()) if (p != null) Check($"{p.ppeID} name", p.name);
            foreach (var t in sop.tools ?? new List<SopTool>())
                if (t != null) { Check($"{t.toolID} name", t.name); Check($"{t.toolID} specification", t.specification); }
            foreach (var h in sop.hazards ?? new List<SopHazard>())
                if (h != null) { Check($"{h.hazardID} description", h.description); Check($"{h.hazardID} control", h.control); }
            foreach (var s in sop.steps ?? new List<SopStepData>())
                if (s != null)
                {
                    Check($"{s.stepID} title", s.title); Check($"{s.stepID} instruction", s.instruction);
                    Check($"{s.stepID} expected outcome", s.expectedOutcome); Check($"{s.stepID} caution", s.caution);
                }
            return found;
        }

        private static bool SameSet(List<string> a, List<string> b)
        {
            var x = new HashSet<string>(a ?? new List<string>());
            var y = new HashSet<string>(b ?? new List<string>());
            return x.SetEquals(y);
        }

        private static void CheckUnique<T>(List<T> list, System.Func<T, string> id, string kind, string who,
                                           UnityEngine.Object ctx, List<ValidationIssue> issues)
        {
            if (list == null) return;
            var seen = new HashSet<string>();
            foreach (var item in list)
            {
                string key = id(item);
                if (item == null) continue;
                if (string.IsNullOrWhiteSpace(key)) { issues.Add(Error($"{who}: a {kind} has an empty ID.", ctx)); continue; }
                if (!seen.Add(key)) issues.Add(Error($"{who}: duplicate {kind} ID '{key}'.", ctx));
            }
        }

        private static ValidationIssue Error(string m, UnityEngine.Object c = null) =>
            new ValidationIssue { Severity = ValidationSeverity.Error, Message = m, Context = c };
        private static ValidationIssue Warning(string m, UnityEngine.Object c = null) =>
            new ValidationIssue { Severity = ValidationSeverity.Warning, Message = m, Context = c };
        private static ValidationIssue Info(string m, UnityEngine.Object c = null) =>
            new ValidationIssue { Severity = ValidationSeverity.Info, Message = m, Context = c };
    }
}
