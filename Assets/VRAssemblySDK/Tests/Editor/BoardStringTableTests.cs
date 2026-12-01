using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using VRAssemblySDK;
using VRAssemblySDK.UI.ProcedureBoard;
using VRAssemblySDK.Visuals.Feedback;

namespace VRAssemblySDK.Tests
{
    /// <summary>
    /// Board/label chrome text comes from BoardStringTable, threaded the same way ProcedureBoardStyleSettings
    /// already is (UNIVERSALITY_EVALUATION.md #8). Covers: a custom table actually reaches every rendered
    /// label, and the SHARED DEFAULT matches the English strings that were hard-coded before this existed
    /// (so a board/label with no table assigned is byte-identical to before).
    /// </summary>
    public class BoardStringTableTests
    {
        private const BindingFlags NonPublic = BindingFlags.NonPublic | BindingFlags.Instance;
        private readonly List<Object> _cleanup = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup) if (o != null) Object.DestroyImmediate(o);
            _cleanup.Clear();
        }

        private T Track<T>(T o) where T : Object { _cleanup.Add(o); return o; }

        private static string TextField(object target, string fieldName) =>
            ((Text)target.GetType().GetField(fieldName, NonPublic).GetValue(target)).text;

        private static void SetField(object target, string fieldName, object value) =>
            target.GetType().GetField(fieldName, NonPublic).SetValue(target, value);

        private BoardStringTable CustomTable()
        {
            var t = Track(ScriptableObject.CreateInstance<BoardStringTable>());
            t.boardTitle = "ASSEMBLY GUIDE"; t.emptyStateMessage = "No hay pasos.";
            t.targetPrefix = "OBJETIVO  "; t.safetyNoteHeader = "NOTA DE SEGURIDAD";
            t.toolsRequiredHeader = "HERRAMIENTAS"; t.hintHeader = "PISTA";
            t.viewMoreDetailsButton = "MÁS DETALLES"; t.hideDetailsButton = "OCULTAR DETALLES";
            t.detailsButton = "DETALLES"; t.noHintButton = "SIN PISTA"; t.hideHintButton = "OCULTAR PISTA";
            t.resetButton = "REINICIAR"; t.confirmResetButton = "¿CONFIRMAR?";
            t.assemblyCompleteMessage = "¡Montaje completo!"; t.doneMessage = "Hecho";
            t.stepActiveBadge = "ACTIVO"; t.labelCurrentBadge = "ACTUAL";
            return t;
        }

        private static AssemblyStepData FullStep() => new AssemblyStepData
        {
            title = "Install bolt", instruction = "Install the bolt.",
            safetyNote = "Wear gloves.", hint = "Turn clockwise.",
            requiredTools = { "Wrench" }, requiredPartIDs = { "Bolt" },
        };

        private ProcedureBoardController NewBoard(BoardStringTable strings)
        {
            var go = Track(new GameObject("Board"));
            var c = go.AddComponent<ProcedureBoardController>();
            if (strings != null) SetField(c, "_strings", strings);
            SetField(c, "_boardTitle", "");   // defer to the table's boardTitle
            c.EnsureBuilt();
            return c;
        }

        private AssemblyDefinition Def(params AssemblyStepData[] steps)
        {
            var def = Track(ScriptableObject.CreateInstance<AssemblyDefinition>());
            def.mode = AssemblyMode.Ordered;
            def.parts.Add(Track(ScriptableObject.CreateInstance<AssemblyPartData>())); def.parts[0].partID = "Bolt";
            def.steps = steps.ToList();
            for (int i = 0; i < def.steps.Count; i++) def.steps[i].stepIndex = i;
            return def;
        }

        // ── Default == the original hard-coded English (backward compatibility) ──

        [Test]
        public void Default_MatchesTheOriginalHardCodedEnglish()
        {
            var table = BoardStringTable.Resolve(null);
            Assert.AreEqual("PROCEDURE BOARD", table.boardTitle);
            Assert.AreEqual("SAFETY NOTE", table.safetyNoteHeader);
            Assert.AreEqual("TOOLS REQUIRED", table.toolsRequiredHeader);
            Assert.AreEqual("HINT", table.hintHeader);
            Assert.AreEqual("TARGET  ", table.targetPrefix);
            Assert.AreEqual("RESET", table.resetButton);
            Assert.AreEqual("CONFIRM RESET?", table.confirmResetButton);
            Assert.AreEqual("Assembly Complete!", table.assemblyCompleteMessage);
            Assert.AreEqual("Done", table.doneMessage);
            Assert.AreEqual("ACTIVE", table.Badge(ProcedureStepState.Active));
            Assert.AreEqual("CURRENT", table.Badge(PartLabelState.Current));
        }

        [Test]
        public void NoTableAssigned_RendersIdenticallyToBefore()
        {
            var c = NewBoard(null);
            SetField(c, "_boardTitle", "PROCEDURE BOARD");   // explicit, as every pre-existing authored board has it
            c.Present(Def(FullStep()), 0, false);

            Assert.AreEqual("SAFETY NOTE", TextField(c.Detail, "_safetyHeader"));
            Assert.AreEqual("TOOLS REQUIRED", TextField(c.Detail, "_toolsHeader"));
            Assert.AreEqual("RESET", c.Actions.ResetLabelText);
        }

        // ── A custom table reaches every rendered label ────────────────────

        [Test]
        public void CustomTable_ReachesTheDetailPanel()
        {
            var c = NewBoard(CustomTable());
            c.Present(Def(FullStep()), 0, false);

            Assert.AreEqual("NOTA DE SEGURIDAD", TextField(c.Detail, "_safetyHeader"));
            Assert.AreEqual("HERRAMIENTAS", TextField(c.Detail, "_toolsHeader"));
            StringAssert.StartsWith("OBJETIVO", TextField(c.Detail, "_targetText"));
        }

        [Test]
        public void CustomTable_ReachesTheEmptyStateAndBoardTitle()
        {
            var c = NewBoard(CustomTable());
            c.Present(Def(), 0, false);   // no steps — empty state + header render

            var allTexts = c.GetComponentsInChildren<Text>(true);
            Assert.IsTrue(allTexts.Any(t => t.text == "No hay pasos."), "custom emptyStateMessage must reach the built EmptyState label");
            Assert.IsTrue(allTexts.Any(t => t.text == "ASSEMBLY GUIDE"), "custom boardTitle must reach the header once _boardTitle is empty");
        }

        [Test]
        public void CustomTable_ReachesTheActionBar()
        {
            var c = NewBoard(CustomTable());
            c.Present(Def(FullStep()), 0, false);

            Assert.AreEqual("REINICIAR", c.Actions.ResetLabelText);
        }

        [Test]
        public void Badge_UsesTheGivenTable_AndFallsBackToDefaultWhenNull()
        {
            var table = CustomTable();
            Assert.AreEqual("ACTIVO", ProcedureText.Badge(ProcedureStepState.Active, table));
            Assert.AreEqual("ACTIVE", ProcedureText.Badge(ProcedureStepState.Active));   // zero-arg overload unaffected
            Assert.AreEqual("ACTUAL", ProcedureText.Badge(PartLabelState.Current, table));
        }

        [Test]
        public void PartLabelViewModel_BakesTheBadgeFromTheGivenTable()
        {
            var vm = PartLabelViewModel.Create("Bolt", "Bolt", PartLabelState.Current, CustomTable());
            Assert.AreEqual("ACTUAL", vm.StatusText);

            var fallback = PartLabelViewModel.Create("Bolt", "Bolt", PartLabelState.Current);
            Assert.AreEqual("CURRENT", fallback.StatusText);
        }

        [Test]
        public void AssemblyFlowVisualizer_UsesTheAssignedTable()
        {
            var go = Track(new GameObject("Visualizer"));
            var viz = go.AddComponent<AssemblyFlowVisualizer>();
            var instructionText = Track(new GameObject("Instruction")).AddComponent<Text>();
            var stepLabel = Track(new GameObject("StepLabel")).AddComponent<Text>();
            SetField(viz, "_instructionText", instructionText);
            SetField(viz, "_stepLabel", stepLabel);
            SetField(viz, "_strings", CustomTable());

            typeof(AssemblyFlowVisualizer).GetMethod("HandleAssemblyComplete", NonPublic).Invoke(viz, null);

            Assert.AreEqual("¡Montaje completo!", instructionText.text);
            Assert.AreEqual("Hecho", stepLabel.text);
        }
    }
}
