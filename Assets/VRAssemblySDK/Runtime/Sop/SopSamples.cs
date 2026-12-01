#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace VRAssemblySDK.Sop
{
    /// <summary>
    /// Sample SOP content (Editor only — never shipped). The air-filter replacement is the reference procedure for
    /// the first vertical slice; the human-readable version is <c>Content/SOPs/SOP-AF-001_AirFilterReplacement_DRAFT.md</c>.
    /// It is a DRAFT: values an SME must supply are left as "[SME: …]".
    /// </summary>
    public static class SopSamples
    {
        public const string FilterPartID = "air_filter_atlas_copco_g75_comperesor_v1";

        public static SopDefinition AirFilter()
        {
            var sop = ScriptableObject.CreateInstance<SopDefinition>();
            sop.name = "SOP-AF-001";
            sop.sopID = "SOP-AF-001";
            sop.title = "Air Filter Removal and Reinstallation — Atlas Copco G75 compressor air filter, generator-mounted";
            sop.revision = "0.1";
            sop.status = SopStatus.Draft;
            sop.owner = "[SME: name / role]";
            sop.sourceDocuments = new List<string> { "[SME: manufacturer manual section / internal work instruction number]" };
            sop.purpose = "Replace the compressor air filter element safely and correctly, without letting foreign objects reach the intake.";
            sop.scope = "Planned maintenance of the generator-mounted unit with the machine stopped and isolated.";
            sop.prerequisites = new List<string>
            {
                "The machine is stopped and has cooled to a safe-to-touch temperature. [SME: time / temperature]",
                "A replacement filter element of the correct part number is available. [SME: part number]",
                "The work area around the housing is clean, with a clear surface (the parts tray) to set parts down on.",
                "The technician is trained and authorised for lock-out / tag-out on this unit."
            };

            sop.ppe = new List<SopPpe>
            {
                new SopPpe { ppeID = "PPE-01", name = "Safety glasses" },
                new SopPpe { ppeID = "PPE-02", name = "Work gloves (cut-resistant)" },
                new SopPpe { ppeID = "PPE-03", name = "Dust mask (FFP2 or better) [SME: confirm class]" },
                new SopPpe { ppeID = "PPE-04", name = "Safety footwear" }
            };

            sop.tools = new List<SopTool>
            {
                new SopTool { toolID = "TOOL-01", name = "Socket / spanner", specification = "[SME: size]" },
                new SopTool { toolID = "TOOL-02", name = "Torque wrench", specification = "[SME: range]" },
                new SopTool { toolID = "TOOL-03", name = "Lint-free cloth", specification = "for wiping the housing seat" }
            };

            sop.hazards = new List<SopHazard>
            {
                new SopHazard { hazardID = "HAZ-01", description = "Unexpected start-up / stored energy", severity = HazardSeverity.Critical,
                                control = "Isolate and lock out; verify zero energy before opening; remove lock-out only after the final check.",
                                controlStepIDs = new List<string> { "SOP-02", "SOP-11" } },
                new SopHazard { hazardID = "HAZ-02", description = "Hot surfaces", severity = HazardSeverity.Medium,
                                control = "Allow the unit to cool; wear gloves.", controlStepIDs = new List<string> { "SOP-01" } },
                new SopHazard { hazardID = "HAZ-03", description = "Dust / particulate from the used element", severity = HazardSeverity.Medium,
                                control = "Wear a dust mask; remove the element gently — do not tap or blow it out.", controlStepIDs = new List<string> { "SOP-01", "SOP-06" } },
                new SopHazard { hazardID = "HAZ-04", description = "Foreign object entering the intake (bolt, tool, debris) — equipment damage", severity = HazardSeverity.High,
                                control = "Clean around the housing before opening; set removed parts on the tray; inspect the housing; make a final parts/tools check.",
                                controlStepIDs = new List<string> { "SOP-03", "SOP-04", "SOP-06", "SOP-07", "SOP-11" } },
                new SopHazard { hazardID = "HAZ-05", description = "Sharp edges on the housing and cover", severity = HazardSeverity.Low,
                                control = "Wear gloves.", controlStepIDs = new List<string> { "SOP-01" } }
            };

            sop.objectives = new List<SopLearningObjective>
            {
                new SopLearningObjective { objectiveID = "LO-1", statement = "Establish a safe working condition before maintenance.",
                    observableBehaviours = new List<string> { "Confirms PPE before touching the unit", "Confirms isolation before opening", "Confirms the final check before lock-out removal" } },
                new SopLearningObjective { objectiveID = "LO-2", statement = "Remove the filter assembly in the correct order, keeping every part.",
                    observableBehaviours = new List<string> { "Removes bolt, then cover, then filter", "Places each removed part on the tray, not on the unit or floor" } },
                new SopLearningObjective { objectiveID = "LO-3", statement = "Prevent foreign objects reaching the intake.",
                    observableBehaviours = new List<string> { "Cleans around the housing first", "Inspects the housing before refitting", "Completes the parts/tools check" } },
                new SopLearningObjective { objectiveID = "LO-4", statement = "Reinstall in the reverse order with correct orientation.",
                    observableBehaviours = new List<string> { "Fits filter, then cover, then bolt", "Seats the filter in the correct orientation" } },
                new SopLearningObjective { objectiveID = "LO-5", statement = "Fasten to specification.",
                    observableBehaviours = new List<string> { "Tightens the bolt with the correct tool to the stated torque" } }
            };

            sop.steps = new List<SopStepData>
            {
                Step("SOP-01", "Put on PPE", "Put on all required PPE.", "PPE-01 to PPE-04 worn before touching the unit.",
                     SopStepKind.Confirmation, SimulationCoverage.NotSimulated, gate: true, critical: true,
                     haz: "HAZ-02,HAZ-03,HAZ-05", ppe: "PPE-01,PPE-02,PPE-03,PPE-04", obj: "LO-1"),
                Step("SOP-02", "Isolate the unit", "Stop the unit, apply lock-out / tag-out and verify zero energy.", "Isolation applied and verified; the unit cannot start.",
                     SopStepKind.Confirmation, SimulationCoverage.NotSimulated, gate: true, critical: true, haz: "HAZ-01", obj: "LO-1"),
                Step("SOP-03", "Clean around the housing", "Wipe dust and debris from around the housing and cover before opening.", "No loose debris near the intake opening.",
                     SopStepKind.Inspection, SimulationCoverage.NotSimulated, haz: "HAZ-04", tools: "TOOL-03", obj: "LO-3"),
                Step("SOP-04", "Remove the retaining bolt", "Remove the cover retaining bolt and place it on the parts tray.", "Bolt removed and on the tray, not dropped or left on the unit.",
                     SopStepKind.Action, SimulationCoverage.Simulated, critical: true, haz: "HAZ-04", tools: "TOOL-01", obj: "LO-2",
                     caution: "Nothing may be held or set down over the open intake.", action: StepAction.Remove, parts: "Bolt"),
                Step("SOP-05", "Remove the cover", "Remove the filter cover and place it on the parts tray.", "Cover off and on the tray.",
                     SopStepKind.Action, SimulationCoverage.Simulated, haz: "HAZ-05", obj: "LO-2", action: StepAction.Remove, parts: "Cover"),
                Step("SOP-06", "Remove the used air filter", "Lift out the used air filter element and place it on the parts tray.", "Element removed without tapping or dropping it.",
                     SopStepKind.Action, SimulationCoverage.Simulated, critical: true, haz: "HAZ-03,HAZ-04", obj: "LO-2,LO-3",
                     caution: "Do not tap or blow out the used element. Nothing may be held or set down over the open intake.",
                     action: StepAction.Remove, parts: FilterPartID),
                Step("SOP-07", "Inspect the housing", "Inspect the housing and intake for debris or damage; wipe the seat.", "Housing clean and undamaged.",
                     SopStepKind.Inspection, SimulationCoverage.NotSimulated, critical: true, haz: "HAZ-04", tools: "TOOL-03", obj: "LO-3"),
                Step("SOP-08", "Fit the new air filter", "Fit the new air filter element, correctly oriented and fully seated.", "Element seated flush in the housing.",
                     SopStepKind.Action, SimulationCoverage.Simulated, critical: true, haz: "HAZ-04", obj: "LO-4",
                     caution: "Nothing may be held or set down over the open intake.", action: StepAction.Install, parts: FilterPartID),
                Step("SOP-09", "Refit the cover", "Refit the filter cover.", "Cover seated on the housing.",
                     SopStepKind.Action, SimulationCoverage.Simulated, haz: "HAZ-05", obj: "LO-4", action: StepAction.Install, parts: "Cover"),
                Step("SOP-10", "Tighten the bolt", "Refit the retaining bolt and tighten to specification.", "Bolt tightened to [SME: torque].",
                     SopStepKind.Action, SimulationCoverage.Simulated, critical: true, haz: "HAZ-04", tools: "TOOL-01,TOOL-02", obj: "LO-4,LO-5",
                     action: StepAction.Install, parts: "Bolt"),
                Step("SOP-11", "Final check and lock-out removal", "Check that all parts and tools are accounted for, then remove lock-out.", "No loose parts or tools; lock-out removed only after this check.",
                     SopStepKind.Confirmation, SimulationCoverage.NotSimulated, gate: true, critical: true, haz: "HAZ-01,HAZ-04", obj: "LO-1,LO-3")
            };

            return sop;
        }

        private static SopStepData Step(string id, string title, string instruction, string outcome, SopStepKind kind, SimulationCoverage coverage,
                                        bool gate = false, bool critical = false, string haz = "", string ppe = "", string tools = "", string obj = "",
                                        string caution = "", StepAction action = StepAction.Install, string parts = "")
        {
            return new SopStepData
            {
                stepID = id, title = title, instruction = instruction, expectedOutcome = outcome, caution = caution,
                kind = kind, coverage = coverage, isSafetyGate = gate, isCritical = critical,
                hazardIDs = Split(haz), ppeIDs = Split(ppe), toolIDs = Split(tools), objectiveIDs = Split(obj),
                expectedAction = action, expectedPartIDs = Split(parts)
            };
        }

        private static List<string> Split(string csv) =>
            string.IsNullOrEmpty(csv) ? new List<string>() : new List<string>(csv.Split(','));
    }
}
#endif
