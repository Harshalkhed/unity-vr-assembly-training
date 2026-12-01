using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRAssemblySDK.Sop
{
    /// <summary>Lifecycle of an SOP revision (PRD 6.1: approval status, superseded versions).</summary>
    public enum SopStatus { Draft = 0, InReview = 1, Approved = 2, Superseded = 3, Retired = 4 }

    public enum HazardSeverity { Low = 0, Medium = 1, High = 2, Critical = 3 }

    /// <summary>What kind of thing the SOP step asks of the learner.</summary>
    public enum SopStepKind { Action = 0, Confirmation = 1, Inspection = 2 }

    /// <summary>Whether the current simulation represents the step.</summary>
    public enum SimulationCoverage { Simulated = 0, NotSimulated = 1 }

    /// <summary>A hazard and how the procedure controls it.</summary>
    [Serializable]
    public class SopHazard
    {
        [Tooltip("Stable ID, e.g. HAZ-01. Referenced by steps.")]
        public string hazardID;
        public string description;
        public HazardSeverity severity;

        [TextArea(1, 3)]
        [Tooltip("How the hazard is controlled, in words (shown to the learner).")]
        public string control;

        [Tooltip("The step(s) that perform the control. High/Critical hazards need at least one.")]
        public List<string> controlStepIDs = new();
    }

    [Serializable]
    public class SopPpe
    {
        public string ppeID;
        public string name;
        public bool mandatory = true;
    }

    [Serializable]
    public class SopTool
    {
        public string toolID;
        public string name;
        [Tooltip("Size / range / part number — whatever the SOP specifies.")]
        public string specification;
    }

    /// <summary>A learning objective with the observable behaviours an assessment can check.</summary>
    [Serializable]
    public class SopLearningObjective
    {
        public string objectiveID;
        public string statement;
        public List<string> observableBehaviours = new();
    }

    /// <summary>One step of the approved procedure.</summary>
    [Serializable]
    public class SopStepData
    {
        [Tooltip("Stable ID, e.g. SOP-04. Survives reordering; simulation steps link to it.")]
        public string stepID;
        public string title;

        [TextArea(2, 4)] public string instruction;
        [TextArea(1, 3)] [Tooltip("What must be true when the step is done.")]
        public string expectedOutcome;
        [TextArea(1, 2)] [Tooltip("Short warning shown with the step.")]
        public string caution;

        public SopStepKind kind = SopStepKind.Action;
        public SimulationCoverage coverage = SimulationCoverage.Simulated;

        [Tooltip("Must be satisfied before the procedure may continue (PPE, isolation, final check…).")]
        public bool isSafetyGate;
        [Tooltip("Skipping or getting this wrong is a critical error in an assessed attempt.")]
        public bool isCritical;

        public List<string> hazardIDs = new();
        public List<string> ppeIDs = new();
        public List<string> toolIDs = new();
        public List<string> objectiveIDs = new();

        [Header("Simulation expectation (Simulated steps)")]
        [Tooltip("What kind of simulation step this must link to. PartPlacement (default) uses action/expectedPartIDs " +
                 "below, unchanged. The other kinds use expectedTargetID/expectedMinWaitSeconds instead — see STEP_MODEL_GENERALIZATION_PLAN.md.")]
        public StepKind expectedStepKind = StepKind.PartPlacement;

        [Tooltip("PartPlacement only: what the simulation step must do. The validator flags drift.")]
        public StepAction expectedAction = StepAction.Install;
        [Tooltip("PartPlacement only: part IDs the linked simulation step must act on.")]
        public List<string> expectedPartIDs = new();

        [Tooltip("Operate/UseTool/Inspect/Confirm only: the target ID the linked simulation step's criterion must " +
                 "match. Empty = any target (only the step kind is checked).")]
        public string expectedTargetID;
        [Tooltip("Wait only: the simulation step's waitSeconds must be at least this. 0 = no minimum enforced.")]
        public float expectedMinWaitSeconds;
    }

    /// <summary>
    /// One approved (or draft) revision of a standard operating procedure — the head of the PRD's traceability
    /// chain: SOP step → learning objective → simulation action → assessment rule → evidence → result.
    ///
    /// Revisions are separate assets (never edited in place once Approved), so a learner attempt can reference
    /// the exact revision it was trained on. List order of <see cref="steps"/> is the procedure order.
    /// </summary>
    [CreateAssetMenu(fileName = "SOP_New", menuName = "VR Assembly SDK/SOP/SOP Definition", order = 50)]
    public class SopDefinition : ScriptableObject
    {
        [Header("Identity & lifecycle")]
        [Tooltip("Stable ID shared by every revision, e.g. SOP-AF-001.")]
        public string sopID;
        public string title;
        [Tooltip("Revision of this SOP, e.g. 0.1 (draft) or 1.0.")]
        public string revision = "0.1";
        public SopStatus status = SopStatus.Draft;
        public string owner;
        public string approver;
        [Tooltip("ISO date, e.g. 2026-11-01. Required once Approved.")]
        public string effectiveDate;
        [Tooltip("The revision this one replaces, e.g. 0.9 (informational).")]
        public string supersedesRevision;
        [Tooltip("Source manual / work-instruction references.")]
        public List<string> sourceDocuments = new();

        [Header("Scope")]
        [TextArea(2, 5)] public string purpose;
        [TextArea(2, 5)] public string scope;
        public List<string> prerequisites = new();

        [Header("Safety")]
        public List<SopHazard> hazards = new();
        public List<SopPpe> ppe = new();
        public List<SopTool> tools = new();

        [Header("Learning")]
        public List<SopLearningObjective> objectives = new();

        [Header("Procedure")]
        public List<SopStepData> steps = new();

        /// <summary>"SOP-AF-001 r0.1" — what an attempt record should store.</summary>
        public string VersionLabel => $"{sopID} r{revision}";

        // ── Lookups (built on demand; ScriptableObject edits can reorder lists) ──

        public bool TryGetStep(string id, out SopStepData step) => Find(steps, s => s.stepID == id, out step);
        public bool TryGetHazard(string id, out SopHazard hazard) => Find(hazards, h => h.hazardID == id, out hazard);
        public bool TryGetPpe(string id, out SopPpe item) => Find(ppe, p => p.ppeID == id, out item);
        public bool TryGetTool(string id, out SopTool tool) => Find(tools, t => t.toolID == id, out tool);
        public bool TryGetObjective(string id, out SopLearningObjective objective) => Find(objectives, o => o.objectiveID == id, out objective);

        public int IndexOfStep(string id)
        {
            for (int i = 0; i < (steps?.Count ?? 0); i++)
                if (steps[i] != null && steps[i].stepID == id) return i;
            return -1;
        }

        private static bool Find<T>(List<T> list, Func<T, bool> match, out T found) where T : class
        {
            if (list != null)
                foreach (var item in list)
                    if (item != null && match(item)) { found = item; return true; }
            found = null;
            return false;
        }
    }
}
