using System.Collections.Generic;
using System.Linq;

namespace VRAssemblySDK.Sop
{
    /// <summary>
    /// Links an assembly's simulation steps to the SOP steps they implement, by matching action + part set in
    /// procedure order. A starting point for existing assemblies; the result is plain data (<c>sopStepID</c> on each
    /// step) the author can adjust, and <see cref="Validation.SopValidator"/> then keeps honest.
    /// </summary>
    public static class SopLinker
    {
        public sealed class LinkReport
        {
            public readonly List<string> Linked = new();            // "sim step 0 → SOP-04"
            public readonly List<string> UnlinkedSopSteps = new();  // simulated SOP steps nothing matched
            public readonly List<int> UnlinkedSimSteps = new();     // simulation steps nothing matched
            public bool Complete => UnlinkedSopSteps.Count == 0 && UnlinkedSimSteps.Count == 0;
        }

        /// <param name="overwriteExisting">When false, steps that already have a sopStepID are left alone.</param>
        public static LinkReport AutoLink(AssemblyDefinition def, SopDefinition sop, bool overwriteExisting = false)
        {
            var report = new LinkReport();
            if (def == null || sop == null) return report;

            def.sop = sop;
            var taken = new HashSet<int>();
            if (!overwriteExisting)
                for (int i = 0; i < (def.steps?.Count ?? 0); i++)
                    if (def.steps[i] != null && !string.IsNullOrWhiteSpace(def.steps[i].sopStepID)) taken.Add(i);

            int cursor = 0;   // keep procedure order: each SOP step matches at or after the previous match
            foreach (var s in sop.steps ?? new List<SopStepData>())
            {
                if (s == null || s.coverage != SimulationCoverage.Simulated || s.kind != SopStepKind.Action) continue;

                int match = -1;
                for (int i = cursor; i < (def.steps?.Count ?? 0); i++)
                {
                    var sim = def.steps[i];
                    if (sim == null || taken.Contains(i)) continue;
                    if (!Matches(sim, s)) continue;
                    match = i; break;
                }

                if (match < 0) { report.UnlinkedSopSteps.Add(s.stepID); continue; }

                def.steps[match].sopStepID = s.stepID;
                taken.Add(match);
                cursor = match + 1;
                report.Linked.Add($"simulation step {match} → {s.stepID}");
            }

            for (int i = 0; i < (def.steps?.Count ?? 0); i++)
                if (def.steps[i] != null && string.IsNullOrWhiteSpace(def.steps[i].sopStepID)) report.UnlinkedSimSteps.Add(i);

            return report;
        }

        /// <summary>Does a simulation step satisfy what an SOP step expects of it? PartPlacement matches on
        /// action + exact part set (unchanged behaviour); the other kinds match on step kind + target (STEP_MODEL_GENERALIZATION_PLAN.md).</summary>
        private static bool Matches(AssemblyStepData sim, SopStepData expected)
        {
            if (expected.expectedStepKind == StepKind.PartPlacement)
                return sim.stepKind == StepKind.PartPlacement && sim.action == expected.expectedAction
                    && new HashSet<string>(sim.requiredPartIDs ?? new List<string>()).SetEquals(expected.expectedPartIDs ?? new List<string>());

            if (sim.stepKind != expected.expectedStepKind) return false;
            if (expected.expectedStepKind == StepKind.Wait) return true;   // duration isn't a matching key, only a later validator check
            return string.IsNullOrEmpty(expected.expectedTargetID) || sim.criterion?.targetID == expected.expectedTargetID;
        }
    }
}
