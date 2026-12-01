using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRAssemblySDK
{
    /// <summary>
    /// What a part does when released outside any socket/tray — a free drop in open space
    /// (UNIVERSALITY_EVALUATION.md #7). <see cref="Stay"/> is the default and preserves behaviour from before
    /// this existed exactly: authored gravity applies, so a gravity-off part stays wherever it was let go.
    /// </summary>
    public enum PlacementPolicy
    {
        /// <summary>Default — unchanged behaviour. Authored gravity/physics applies; nothing is forced.</summary>
        Stay = 0,
        /// <summary>Gravity is forced on so the part drops, regardless of its authored gravity setting.</summary>
        Fall = 1,
        /// <summary>The part returns to its authored starting pose, as if the session had reset just it.</summary>
        ReturnToStart = 2,
        /// <summary>The part is seated in its tray/table staging slot, if one is defined for it.</summary>
        ToTray = 3,
    }

    /// <summary>What the trainee must DO with a step's parts.</summary>
    public enum StepAction
    {
        /// <summary>Place the parts into their sockets (assembly — default, backward compatible).</summary>
        Install = 0,
        /// <summary>Take the parts OUT of their sockets (maintenance / disassembly).</summary>
        Remove  = 1
    }

    /// <summary>
    /// What completes a step (STEP_MODEL_GENERALIZATION_PLAN.md). <see cref="PartPlacement"/> is the default so
    /// every step authored before this existed deserialises unchanged and keeps using <see cref="StepAction"/> /
    /// <see cref="AssemblyStepData.requiredPartIDs"/> exactly as before. The other kinds are completed by
    /// <c>AssemblySessionManager.ReportAction</c> against <see cref="AssemblyStepData.criterion"/>, except
    /// <see cref="Wait"/>, which needs no report — it is satisfied by the session clock alone.
    /// </summary>
    public enum StepKind { PartPlacement = 0, Operate = 1, UseTool = 2, Inspect = 3, Confirm = 4, Wait = 5 }

    /// <summary>How a reported value is compared against <see cref="ActionCriterion.requiredValue"/>.</summary>
    public enum Comparison { AtLeast = 0, AtMost = 1, Equals = 2, InRange = 3 }

    /// <summary>
    /// The completion rule for an Operate/UseTool/Inspect/Confirm step: one shared shape rather than one per kind,
    /// since all four reduce to "compare a reported value against a threshold" (see the plan doc for why).
    /// </summary>
    [Serializable]
    public class ActionCriterion
    {
        [Tooltip("The control/tool/inspection point this step acts on. AssemblySessionManager.ReportAction " +
                 "reports are matched against this — a report for any other target ID is ignored.")]
        public string targetID;

        public Comparison comparison = Comparison.AtLeast;
        [Tooltip("Threshold for AtLeast/AtMost/Equals, and the lower bound for InRange.")]
        public float requiredValue;
        [Tooltip("InRange only: the upper bound.")]
        public float requiredValueMax;
        [Tooltip("Applied to Equals and InRange.")]
        public float tolerance;

        [Tooltip("UseTool steps typically report one measurement per discrete action (one turn, one hit) and want " +
                 "those added up; Operate/Inspect/Confirm typically report the current state and want the latest " +
                 "value used instead. Off (default) = overwrite with the latest report; on = sum every report.")]
        public bool accumulate;
    }

    /// <summary>
    /// One step in an ordered assembly sequence.
    /// Serialised inside AssemblyDefinition.steps[].
    /// </summary>
    [Serializable]
    public class AssemblyStepData
    {
        [Tooltip("Zero-based step index. Must be unique within the assembly.")]
        public int stepIndex;

        [Tooltip("Install: place parts into sockets. Remove: take them out " +
                 "(maintenance procedures, e.g. 'remove the bolt').")]
        public StepAction action = StepAction.Install;

        [Header("Step kind (optional — default PartPlacement keeps the fields above in effect)")]
        [Tooltip("PartPlacement (default) uses 'action'/'requiredPartIDs' above, unchanged. The other kinds are " +
                 "completed via AssemblySessionManager.ReportAction against 'criterion' (Wait needs neither).")]
        public StepKind stepKind = StepKind.PartPlacement;

        [Tooltip("Required when stepKind is Operate/UseTool/Inspect/Confirm. Must be empty for PartPlacement/Wait.")]
        public ActionCriterion criterion;

        [Tooltip("Wait steps only: seconds the step must remain current before it completes on its own.")]
        public float waitSeconds;

        [Tooltip("Human-readable instruction shown to the trainee.")]
        public string instruction;

        [Tooltip("Part IDs that must all be placed to complete this step.")]
        public List<string> requiredPartIDs = new();

        [Tooltip("Optional hint shown after a configurable delay.")]
        [TextArea(1, 3)]
        public string hint;

        [Tooltip("Guidance shown to the learner when this step contributes to a FAILED assessment attempt (PRD " +
                 "FR 3: authors configure remediation like hints/hazards). Empty = fall back to hint, then safetyNote.")]
        [TextArea(1, 3)]
        public string remediation;

        [Tooltip("Time limit in seconds. 0 = no limit.")]
        public float timeLimitSeconds = 0f;

        [Tooltip("Remove steps only: the step is complete only once each removed part has also been " +
                 "placed in its tray/table staging slot (a socket with Role = Staging). " +
                 "Off = removal alone completes the step (previous behaviour).")]
        public bool stageOnTray = false;

        // ── Procedure Board content (all optional, presentation only) ─────
        // Added for PHASE1_PROCEDURE_BOARD_UI_SPEC.md. Existing assets
        // deserialise with these empty; the board falls back gracefully.

        [Header("SOP link (optional)")]
        [Tooltip("The SOP step this simulation step implements (e.g. SOP-04). Empty = not linked to an SOP.")]
        public string sopStepID;

        [Header("Procedure Board (optional)")]
        [Tooltip("Stable step ID that survives reordering. Empty = auto 'step-<index>'.")]
        public string stepID;

        [Tooltip("Short tile title. Empty = derived from the instruction.")]
        public string title;

        [Tooltip("Longer description shown behind 'More details' (progressive disclosure).")]
        [TextArea(2, 6)]
        public string detail;

        [Tooltip("Safety note shown with an amber warning accent. Empty = no safety panel.")]
        [TextArea(1, 3)]
        public string safetyNote;

        [Tooltip("Tools required for this step, one entry per tool.")]
        public List<string> requiredTools = new();

        [Tooltip("Optional small icon shown on the tile.")]
        public Sprite icon;

        [Tooltip("Optional reference image/diagram shown in the detail panel.")]
        public Sprite media;

        // ── Safety gates & critical errors (data, not text — PRD 6.4/6.5) ──

        [Header("Safety (optional)")]
        [Tooltip("This step enforces a safety precondition: its sockets stay disabled until every gate in " +
                 "requiredGateIDs is confirmed (AssemblySessionManager.ConfirmGate).")]
        public bool isSafetyGate;

        [Tooltip("Gate IDs (VRAssemblySDK.Safety.SafetyGateData.gateID, from AssemblyDefinition.safetyGates) that " +
                 "must be confirmed before this step's sockets unlock. Empty = no precondition.")]
        public System.Collections.Generic.List<string> requiredGateIDs = new();

        [Tooltip("Part IDs that must NOT be installed or removed during this step. A violation is recorded " +
                 "immediately, with severity taken from isCritical.")]
        public System.Collections.Generic.List<string> forbiddenPartIDs = new();

        [Tooltip("A forbidden-action violation during this step is a CRITICAL error (fails the assessment) " +
                 "rather than a warning.")]
        public bool isCritical;

        /// <summary>Stable ID for this step; falls back to its position.</summary>
        public string ResolvedStepID =>
            string.IsNullOrWhiteSpace(stepID) ? $"step-{stepIndex}" : stepID;
    }

    // ─────────────────────────────────────────────────────────────────────
    // Runtime session data (NOT a ScriptableObject — serialised to JSON)
    // ─────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Captures the complete runtime state of a training session for save/restore.
    /// Serialised as JSON by the save/load system.
    /// </summary>
    [Serializable]
    public class AssemblySessionData
    {
        public string sessionID;
        public string assemblyID;

        [Tooltip("SOP revision the session ran against, e.g. 'SOP-AF-001 r0.1'. Empty = recorded before content pinning.")]
        public string sopVersion;
        [Tooltip("ContentManifest.Reference ('<assemblyID>#<hash>') of the exact content pinned at session start. Empty = unpinned.")]
        public string contentRef;

        public DateTime startedAt;
        public DateTime savedAt;
        public int currentStepIndex;
        public List<PartSnapState> partStates = new();
        public float elapsedSeconds;
    }

    /// <summary>
    /// Snapshot of a single part's snap state within a session.
    /// </summary>
    [Serializable]
    public class PartSnapState
    {
        public string partID;
        public string snappedToSocketID; // null = not yet snapped
        public bool isLocked;

        // Fallback world position/rotation if socket reference is lost
        public Vector3    worldPosition;
        public Quaternion worldRotation;
    }
}
