using System.Collections.Generic;
using UnityEngine;
using VRAssemblySDK.Attempts;
using VRAssemblySDK.Sop;

namespace VRAssemblySDK.UI.ProcedureBoard
{
    /// <summary>Tile state. Derived from session state — never authored, never advanced by the UI.</summary>
    public enum ProcedureStepState
    {
        Unavailable = 0,   // locked, later in the sequence
        Available   = 1,   // next up
        Active      = 2,   // the current step
        Completed   = 3,
        Blocked     = 4    // current step with an error/warning raised
    }

    public enum PartLabelState { Available, Current, Ready, Completed, Blocked, Error }

    /// <summary>
    /// Text cues that accompany colour so state never relies on hue alone. Thin convenience wrapper over
    /// <see cref="BoardStringTable"/> (which holds the actual strings) — kept so existing call sites that have
    /// no table reference handy still compile and render identically, using the shared default table.
    /// </summary>
    public static class ProcedureText
    {
        public static string Badge(ProcedureStepState s) => Badge(s, null);
        public static string Badge(ProcedureStepState s, BoardStringTable table) => BoardStringTable.Resolve(table).Badge(s);

        public static string Badge(PartLabelState s) => Badge(s, null);
        public static string Badge(PartLabelState s, BoardStringTable table) => BoardStringTable.Resolve(table).Badge(s);
    }

    /// <summary>Read-only presentation snapshot of one procedure step.</summary>
    public sealed class ProcedureStepViewModel
    {
        public string StepID;
        public int    Index;
        public int    Number => Index + 1;
        public string Title;
        public string Preview;
        public string Detail;
        public string SafetyNote;
        public string Hint;
        public string TargetParts;
        public IReadOnlyList<string> Tools;
        public Sprite Icon;
        public Sprite Media;
        public ProcedureStepState State;

        [Tooltip("Set when this step has a flagged item in the current (failed) attempt's RemediationPlan.")]
        public string RemediationGuidance;
        public bool   RemediationCritical;

        public bool IsLocked  => State == ProcedureStepState.Unavailable;
        public bool IsCurrent => State == ProcedureStepState.Active || State == ProcedureStepState.Blocked;
    }

    /// <summary>Read-only presentation snapshot of one spatial part label.</summary>
    public struct PartLabelViewModel
    {
        public string         PartID;
        public string         DisplayName;
        public PartLabelState State;
        public string         StatusText;

        public static PartLabelViewModel Create(string partID, string displayName, PartLabelState state, BoardStringTable strings = null) =>
            new PartLabelViewModel
            {
                PartID      = partID,
                DisplayName = string.IsNullOrEmpty(displayName) ? partID : displayName,
                State       = state,
                StatusText  = ProcedureText.Badge(state, strings)
            };
    }

    /// <summary>
    /// Pure mapping from authoritative session state to view models. No Unity
    /// scene access, no side effects — the single place tile state is decided,
    /// and trivially unit-testable.
    /// </summary>
    public static class ProcedureBoardViewModelFactory
    {
        private const int TitleFallbackLength = 36;

        /// <param name="errorStepIndex">Step flagged by an error event, or -1.</param>
        /// <param name="remediationPlan">The last failed attempt's plan, if any (<c>TrainingProgressionSystem.
        /// CurrentRemediationPlan</c>) — flags the steps named in its items with guidance text. Null/passed = no flags.</param>
        public static void Build(AssemblyDefinition definition, int currentStepIndex,
                                 bool sessionComplete, int errorStepIndex,
                                 List<ProcedureStepViewModel> results,
                                 RemediationPlan remediationPlan = null)
        {
            results.Clear();
            if (definition == null || definition.mode != AssemblyMode.Ordered ||
                definition.steps == null) return;

            for (int i = 0; i < definition.steps.Count; i++)
            {
                var step = definition.steps[i];
                if (step == null) continue;   // validator reports it; never break the board

                // Content the step does not author itself comes from the SOP step it implements, so safety notes,
                // tools and expected outcomes are written once, in the SOP.
                SopStepData sopStep = null;
                if (definition.sop != null && !string.IsNullOrWhiteSpace(step.sopStepID))
                    definition.sop.TryGetStep(step.sopStepID, out sopStep);

                var remediationItem = remediationPlan != null && !remediationPlan.passed
                    ? remediationPlan.items.Find(it => it.stepID == step.ResolvedStepID)
                    : null;

                results.Add(new ProcedureStepViewModel
                {
                    StepID      = step.ResolvedStepID,
                    Index       = i,
                    Title       = ResolveTitle(step, i, sopStep),
                    Preview     = !string.IsNullOrWhiteSpace(step.instruction) ? step.instruction : sopStep?.instruction ?? string.Empty,
                    Detail      = !string.IsNullOrWhiteSpace(step.detail) ? step.detail : sopStep?.expectedOutcome,
                    SafetyNote  = !string.IsNullOrWhiteSpace(step.safetyNote) ? step.safetyNote : SafetyFromSop(definition.sop, sopStep),
                    Hint        = step.hint,
                    TargetParts = ResolvePartNames(definition, step),
                    Tools       = step.requiredTools != null && step.requiredTools.Count > 0 ? step.requiredTools : ToolsFromSop(definition.sop, sopStep),
                    Icon        = step.icon,
                    Media       = step.media,
                    State       = ResolveState(i, currentStepIndex, sessionComplete, errorStepIndex),
                    RemediationGuidance = remediationItem?.guidance,
                    RemediationCritical = remediationItem?.isCritical ?? false,
                });
            }
        }

        public static ProcedureStepState ResolveState(int index, int current,
                                                      bool sessionComplete, int errorStepIndex)
        {
            if (sessionComplete || index < current) return ProcedureStepState.Completed;
            if (index == current)
                return errorStepIndex == index ? ProcedureStepState.Blocked : ProcedureStepState.Active;
            return index == current + 1 ? ProcedureStepState.Available : ProcedureStepState.Unavailable;
        }

        /// <summary>Completed steps / total, 0..1.</summary>
        public static float Progress(int total, int current, bool sessionComplete)
        {
            if (total <= 0) return 0f;
            if (sessionComplete) return 1f;
            return Mathf.Clamp01(current / (float)total);
        }

        private static string ResolveTitle(AssemblyStepData step, int index, SopStepData sopStep = null)
        {
            if (!string.IsNullOrWhiteSpace(step.title)) return step.title.Trim();
            if (sopStep != null && !string.IsNullOrWhiteSpace(sopStep.title)) return sopStep.title.Trim();
            if (string.IsNullOrWhiteSpace(step.instruction)) return $"Step {index + 1}";

            string text = step.instruction.Trim();
            int stop = text.IndexOfAny(new[] { '.', '\n' });
            if (stop > 0) text = text.Substring(0, stop);
            return text.Length > TitleFallbackLength ? text.Substring(0, TitleFallbackLength).TrimEnd() + "…" : text;
        }

        // Caution first, then each hazard control the step references — what the learner must keep in mind here.
        private static string SafetyFromSop(SopDefinition sop, SopStepData step)
        {
            if (sop == null || step == null) return null;
            var lines = new List<string>(4);
            if (!string.IsNullOrWhiteSpace(step.caution)) lines.Add(step.caution.Trim());
            foreach (var id in step.hazardIDs ?? new List<string>())
                if (sop.TryGetHazard(id, out var h) && !string.IsNullOrWhiteSpace(h.control) && !lines.Contains(h.control.Trim()))
                    lines.Add(h.control.Trim());
            return lines.Count == 0 ? null : string.Join("\n", lines);
        }

        private static List<string> ToolsFromSop(SopDefinition sop, SopStepData step)
        {
            var tools = new List<string>();
            if (sop == null || step == null) return tools;
            foreach (var id in step.toolIDs ?? new List<string>())
                if (sop.TryGetTool(id, out var t))
                    tools.Add(string.IsNullOrWhiteSpace(t.specification) ? t.name : $"{t.name} ({t.specification})");
            return tools;
        }

        private static string ResolvePartNames(AssemblyDefinition definition, AssemblyStepData step)
        {
            if (step.requiredPartIDs == null || step.requiredPartIDs.Count == 0) return string.Empty;

            var names = new List<string>(step.requiredPartIDs.Count);
            foreach (var id in step.requiredPartIDs)
            {
                if (string.IsNullOrEmpty(id)) continue;
                names.Add(definition.TryGetPart(id, out var part) && part != null &&
                          !string.IsNullOrEmpty(part.displayName) ? part.displayName : id);
            }
            return string.Join(", ", names);
        }
    }
}
