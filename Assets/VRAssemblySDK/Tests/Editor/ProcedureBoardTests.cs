using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using VRAssemblySDK;
using VRAssemblySDK.Core;
using VRAssemblySDK.Interfaces;
using VRAssemblySDK.UI.ProcedureBoard;
using VRAssemblySDK.Validation;

namespace VRAssemblySDK.Tests
{
    /// <summary>
    /// Covers PHASE1_PROCEDURE_BOARD_UI_SPEC.md "Cursor Test Handoff": world-space
    /// board, data-driven tiles (add / reorder), state mapping, optional-field
    /// layout safety, colour-independent status cues, subscription hygiene, and
    /// the confirm-before-reset rule. EditMode only — headset legibility and XR
    /// ray interaction still need a device (see the implementation report).
    /// </summary>
    public class ProcedureBoardTests
    {
        private readonly List<Object> _cleanup = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup) if (o != null) Object.DestroyImmediate(o);
            _cleanup.Clear();
        }

        private T Track<T>(T o) where T : Object { _cleanup.Add(o); return o; }

        private static AssemblyStepData Step(string title, string instruction = "Do the thing.") =>
            new AssemblyStepData { title = title, instruction = instruction };

        private AssemblyDefinition Def(params AssemblyStepData[] steps)
        {
            var def = Track(ScriptableObject.CreateInstance<AssemblyDefinition>());
            def.mode  = AssemblyMode.Ordered;
            def.steps = steps.ToList();
            for (int i = 0; i < def.steps.Count; i++) def.steps[i].stepIndex = i;   // what OnValidate does in the Editor
            return def;
        }

        private ProcedureBoardController NewBoard()
        {
            var go = Track(new GameObject("Board"));
            var c = go.AddComponent<ProcedureBoardController>();
            c.EnsureBuilt();
            return c;
        }

        // ── State mapping (view-model factory) ────────────────────────────

        [Test]
        public void StateMapping_FollowsSessionStepCursor()
        {
            Assert.AreEqual(ProcedureStepState.Completed,   ProcedureBoardViewModelFactory.ResolveState(0, 2, false, -1));
            Assert.AreEqual(ProcedureStepState.Active,      ProcedureBoardViewModelFactory.ResolveState(2, 2, false, -1));
            Assert.AreEqual(ProcedureStepState.Available,   ProcedureBoardViewModelFactory.ResolveState(3, 2, false, -1));
            Assert.AreEqual(ProcedureStepState.Unavailable, ProcedureBoardViewModelFactory.ResolveState(4, 2, false, -1));
            Assert.AreEqual(ProcedureStepState.Blocked,     ProcedureBoardViewModelFactory.ResolveState(2, 2, false, 2));
            Assert.AreEqual(ProcedureStepState.Active,      ProcedureBoardViewModelFactory.ResolveState(2, 2, false, 1),
                "An error on a different step must not flag this one.");
            Assert.AreEqual(ProcedureStepState.Completed,   ProcedureBoardViewModelFactory.ResolveState(4, 2, true, -1),
                "A completed session marks every step done.");
        }

        [Test]
        public void Build_ResolvesIdsTitlesAndFallbacks()
        {
            var def = Def(Step("Verify orientation"),
                          new AssemblyStepData { instruction = "Place the cover plate. Then align it." },
                          new AssemblyStepData());
            def.steps[0].stepID = "verify";

            var vms = new List<ProcedureStepViewModel>();
            ProcedureBoardViewModelFactory.Build(def, 0, false, -1, vms);

            Assert.AreEqual(3, vms.Count);
            Assert.AreEqual("verify", vms[0].StepID);
            Assert.AreEqual("step-1", vms[1].StepID, "Empty stepID falls back to position.");
            Assert.AreEqual("Place the cover plate", vms[1].Title, "Title derived from the first sentence.");
            Assert.AreEqual("Step 3", vms[2].Title);
            Assert.AreEqual(3, vms[2].Number);
        }

        [Test]
        public void Build_FreeModeAndNullDefinition_YieldNoTiles()
        {
            var vms = new List<ProcedureStepViewModel> { new ProcedureStepViewModel() };

            ProcedureBoardViewModelFactory.Build(null, 0, false, -1, vms);
            Assert.AreEqual(0, vms.Count);

            var def = Def(Step("A"));
            def.mode = AssemblyMode.Free;
            ProcedureBoardViewModelFactory.Build(def, 0, false, -1, vms);
            Assert.AreEqual(0, vms.Count, "Free mode has no ordered steps to show.");
        }

        [Test]
        public void Build_NullStepEntry_DoesNotBreakBoard()
        {
            var def = Def(Step("A"), Step("B"));
            def.steps.Insert(1, null);

            var vms = new List<ProcedureStepViewModel>();
            Assert.DoesNotThrow(() => ProcedureBoardViewModelFactory.Build(def, 0, false, -1, vms));
            Assert.AreEqual(2, vms.Count);
        }

        [Test]
        public void Progress_IsCompletedFraction()
        {
            Assert.AreEqual(0f,   ProcedureBoardViewModelFactory.Progress(0, 0, false));
            Assert.AreEqual(0.4f, ProcedureBoardViewModelFactory.Progress(5, 2, false), 1e-4f);
            Assert.AreEqual(1f,   ProcedureBoardViewModelFactory.Progress(5, 4, true));
        }

        // ── Board instantiation / data-driven tiles ───────────────────────

        [Test]
        public void Board_BuildsWorldSpaceCanvas_WithoutAnyAssignedViews()
        {
            var c = NewBoard();

            Assert.IsNotNull(c.View);
            Assert.IsNotNull(c.TileList);
            Assert.IsNotNull(c.Detail);
            Assert.IsNotNull(c.Actions);
            Assert.AreEqual(RenderMode.WorldSpace, c.View.Canvas.renderMode);
        }

        [Test]
        public void EnsureBuilt_IsIdempotent()
        {
            var c = NewBoard();
            var canvasBefore = c.View.Canvas;

            c.EnsureBuilt();

            Assert.AreSame(canvasBefore, c.View.Canvas);
            Assert.AreEqual(1, c.GetComponentsInChildren<Canvas>(true).Length);
        }

        [Test]
        public void Tiles_AreGeneratedFromAuthoredSteps_AndAddingAStepAddsATile()
        {
            var c = NewBoard();
            var def = Def(Step("One"), Step("Two"), Step("Three"));

            c.Present(def, 0, false);
            Assert.AreEqual(3, c.TileList.TileCount);

            def.steps.Add(Step("Four"));                       // authoring change only — no code
            def.steps[3].stepIndex = 3;
            c.Present(def, 0, false);

            Assert.AreEqual(4, c.TileList.TileCount);
            Assert.AreEqual("Four", c.TileList.GetTile(3).Title);
        }

        [Test]
        public void Reordering_UpdatesTileOrderAndKeepsStepIds()
        {
            var c = NewBoard();
            var def = Def(Step("Alpha"), Step("Beta"), Step("Gamma"));
            def.steps[0].stepID = "a"; def.steps[1].stepID = "b"; def.steps[2].stepID = "c";
            c.Present(def, 0, false);

            var moved = def.steps[2];
            def.steps.RemoveAt(2);
            def.steps.Insert(0, moved);                        // drag Gamma to the top
            for (int i = 0; i < def.steps.Count; i++) def.steps[i].stepIndex = i;
            c.Present(def, 0, false);

            Assert.AreEqual("Gamma", c.TileList.GetTile(0).Title);
            Assert.AreEqual("Alpha", c.TileList.GetTile(1).Title);
            Assert.AreEqual(new[] { "c", "a", "b" }, c.Steps.Select(s => s.StepID).ToArray());
        }

        [Test]
        public void Removing_Steps_HidesSurplusTiles()
        {
            var c = NewBoard();
            var def = Def(Step("A"), Step("B"), Step("C"));
            c.Present(def, 0, false);

            def.steps.RemoveAt(2);
            c.Present(def, 0, false);

            Assert.AreEqual(2, c.TileList.TileCount);
            Assert.IsNull(c.TileList.GetTile(2));
        }

        [Test]
        public void TileStates_MatchSessionState_AndCarryTextBadges()
        {
            var c = NewBoard();
            var def = Def(Step("A"), Step("B"), Step("C"), Step("D"));

            c.Present(def, 1, false);

            Assert.AreEqual(new[] { "DONE", "ACTIVE", "NEXT", "LOCKED" },
                Enumerable.Range(0, 4).Select(i => c.TileList.GetTile(i).BadgeText).ToArray());
            Assert.AreEqual("STEP 02 / 04", c.View.CounterText);
        }

        [Test]
        public void CompletedSession_ShowsAllDone_AndCompleteHeader()
        {
            var c = NewBoard();
            c.Present(Def(Step("A"), Step("B")), 2, true);

            Assert.IsTrue(Enumerable.Range(0, 2).All(i => c.TileList.GetTile(i).BadgeText == "DONE"));
            Assert.AreEqual("COMPLETE", c.View.CounterText);
            Assert.AreEqual(1f, c.View.ProgressFraction);
        }

        [Test]
        public void NoSteps_ShowsEmptyState_WithoutThrowing()
        {
            var c = NewBoard();
            Assert.DoesNotThrow(() => c.Present(Def(), 0, false));
            Assert.AreEqual(0, c.TileList.TileCount);
            Assert.AreEqual("NO STEPS", c.View.CounterText);
            Assert.IsFalse(c.Detail.SafetyVisible);
        }

        // ── Detail panel ──────────────────────────────────────────────────

        [Test]
        public void Detail_HidesMissingOptionalSections()
        {
            var c = NewBoard();
            c.Present(Def(Step("Bare")), 0, false);

            Assert.AreEqual("Bare", c.Detail.TitleText);
            Assert.IsFalse(c.Detail.SafetyVisible);
            Assert.IsFalse(c.Detail.ToolsVisible);
            Assert.IsFalse(c.Detail.HintVisible);
            Assert.IsFalse(c.Detail.MoreVisible);
            Assert.IsFalse(c.Detail.MoreButtonVisible, "No detail text means no 'more details' button.");
        }

        [Test]
        public void Detail_ShowsAuthoredSafetyToolsAndProgressiveDetails()
        {
            var c = NewBoard();
            var s = Step("Install cover plate");
            s.safetyNote = "Power down first.";
            s.requiredTools = new List<string> { "Hex Driver (5 mm)", "  ", "Torque Wrench" };
            s.detail = "Long SOP text.";
            s.hint = "Align the locating pins.";
            c.Present(Def(s), 0, false);

            Assert.IsTrue(c.Detail.SafetyVisible);
            Assert.IsTrue(c.Detail.ToolsVisible);
            Assert.IsTrue(c.Detail.MoreButtonVisible);
            Assert.IsFalse(c.Detail.MoreVisible, "Details stay collapsed until requested (progressive disclosure).");
            Assert.IsFalse(c.Detail.HintVisible, "Hints are revealed on request only.");

            c.OpenDetails();
            Assert.IsTrue(c.Detail.MoreVisible);

            c.RequestHint();
            Assert.IsTrue(c.Detail.HintVisible);
        }

        [Test]
        public void Hint_WithoutAuthoredHint_IsNoOp_AndButtonDisabled()
        {
            var c = NewBoard();
            c.Present(Def(Step("No hint")), 0, false);

            int requests = 0;
            c.HintRequested += _ => requests++;
            c.RequestHint();

            Assert.AreEqual(0, requests);
            Assert.IsFalse(c.HintShown);
            Assert.IsFalse(c.Actions.HintInteractable);
        }

        // ── Commands never touch authoritative state ──────────────────────

        [Test]
        public void SelectingATile_FocusesDetails_ButDoesNotChangeStepStates()
        {
            var c = NewBoard();
            var def = Def(Step("A", "first"), Step("B", "second"), Step("C", "third"));
            c.Present(def, 0, false);

            int selected = -1;
            c.StepSelected += i => selected = i;
            c.SelectProcedureStep(2);

            Assert.AreEqual(2, selected);
            Assert.AreEqual(2, c.FocusedStepIndex);
            Assert.AreEqual("C", c.Detail.TitleText);
            Assert.AreEqual(ProcedureStepState.Active, c.Steps[0].State, "Selection must not advance or complete anything.");
            Assert.AreEqual(ProcedureStepState.Unavailable, c.Steps[2].State);
        }

        [Test]
        public void SelectProcedureStep_OutOfRange_IsIgnored()
        {
            var c = NewBoard();
            c.Present(Def(Step("A")), 0, false);

            c.SelectProcedureStep(-1);
            c.SelectProcedureStep(5);

            Assert.AreEqual(0, c.FocusedStepIndex);
        }

        [Test]
        public void Reset_RequiresConfirmation_AndTimesOut()
        {
            var c = NewBoard();
            c.Present(Def(Step("A")), 0, false);
            int confirmed = 0;
            c.ResetConfirmed += () => confirmed++;

            c.Actions.PressReset();
            Assert.IsTrue(c.Actions.IsConfirmingReset);
            Assert.AreEqual("CONFIRM RESET?", c.Actions.ResetLabelText);
            Assert.AreEqual(0, confirmed, "First press only arms the reset.");

            c.Actions.Tick(60f);
            Assert.IsFalse(c.Actions.IsConfirmingReset, "Unconfirmed reset disarms after the timeout.");
            Assert.AreEqual("RESET", c.Actions.ResetLabelText);

            c.Actions.PressReset();
            c.Actions.PressReset();
            Assert.AreEqual(1, confirmed);
            Assert.IsFalse(c.Actions.IsConfirmingReset);
        }

        [Test]
        public void PressingAnotherAction_DisarmsPendingReset()
        {
            var c = NewBoard();
            c.Present(Def(Step("A")), 0, false);

            c.Actions.PressReset();
            c.Actions.PressDetails();

            Assert.IsFalse(c.Actions.IsConfirmingReset);
        }

        // ── Subscription hygiene ──────────────────────────────────────────

        [Test]
        public void SessionSubscriptions_AreNotDuplicated_ByRepeatedEnableCycles()
        {
            var c = NewBoard();
            var session = Track(new GameObject("Session")).AddComponent<AssemblySessionManager>();
            typeof(ProcedureBoardController)
                .GetField("_session", BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(c, session);

            int Handlers() => InvocationCount(session, "OnStepAdvanced")
                            + InvocationCount(session, "OnSessionCompleted")
                            + InvocationCount(session, "OnSessionReset");
            c.UnsubscribeSources();   // OnEnable may already have run before the session was assigned
            int baseline = Handlers();

            c.SubscribeSources(); c.SubscribeSources(); c.SubscribeSources();
            Assert.AreEqual(baseline + 3, Handlers(), "One handler per event, however often the board is enabled.");

            c.UnsubscribeSources();
            Assert.AreEqual(baseline, Handlers());

            c.SubscribeSources(); c.UnsubscribeSources(); c.UnsubscribeSources();
            Assert.AreEqual(baseline, Handlers());
        }

        private static int InvocationCount(object target, string eventName)
        {
            var field = target.GetType().GetField(eventName, BindingFlags.NonPublic | BindingFlags.Instance);
            var del = field?.GetValue(target) as System.Delegate;
            return del == null ? 0 : del.GetInvocationList().Length;
        }

        // ── Visibility ────────────────────────────────────────────────────

        [Test]
        public void HiddenBoard_DoesNotBlockRaysOrView_AndKeepsTilesCurrent()
        {
            var c = NewBoard();
            c.Present(Def(Step("A"), Step("B")), 0, false);

            c.View.SetVisible(false, animate: false);
            var group = c.View.GetComponent<CanvasGroup>();
            Assert.AreEqual(0f, group.alpha);
            Assert.IsFalse(group.blocksRaycasts);
            Assert.IsFalse(group.interactable);

            c.Present(Def(Step("A"), Step("B")), 1, false);   // state keeps flowing while hidden
            c.View.SetVisible(true, animate: false);

            Assert.AreEqual("ACTIVE", c.TileList.GetTile(1).BadgeText);
            Assert.IsTrue(group.blocksRaycasts);
        }

        [Test]
        public void Collapse_HidesBodyButKeepsHeader()
        {
            var c = NewBoard();
            c.Present(Def(Step("A")), 0, false);

            c.SetCollapsed(true);

            Assert.IsTrue(c.View.Collapsed);
            Assert.IsFalse(c.TileList.gameObject.activeInHierarchy);
            Assert.AreEqual("STEP 01 / 01", c.View.CounterText);
        }

        // ── Style / accessibility ─────────────────────────────────────────

        [Test]
        public void HighContrast_KeepsSemanticHues_ButRaisesSeparation()
        {
            var normal = Track(ScriptableObject.CreateInstance<ProcedureBoardStyleSettings>());
            var high   = Track(ScriptableObject.CreateInstance<ProcedureBoardStyleSettings>());
            high.highContrast = true;

            Assert.Less(normal.Panel.a, 1f);
            Assert.AreEqual(1f, high.Panel.a, "High contrast panels are opaque.");
            Assert.Greater(high.TextSecondary.grayscale, normal.TextSecondary.grayscale);
            Assert.AreEqual(normal.Accent(ProcedureStepState.Completed), high.Accent(ProcedureStepState.Completed));
            Assert.AreEqual(normal.Accent(PartLabelState.Error), high.Accent(PartLabelState.Error));
        }

        [Test]
        public void EveryStatus_HasUniqueText_SoColourIsNeverTheOnlyCue()
        {
            var stepBadges = System.Enum.GetValues(typeof(ProcedureStepState))
                .Cast<ProcedureStepState>().Select(ProcedureText.Badge).ToList();
            var labelBadges = System.Enum.GetValues(typeof(PartLabelState))
                .Cast<PartLabelState>().Select(ProcedureText.Badge).ToList();

            Assert.IsTrue(stepBadges.All(s => !string.IsNullOrEmpty(s)));
            Assert.AreEqual(stepBadges.Count,  stepBadges.Distinct().Count());
            Assert.AreEqual(labelBadges.Count, labelBadges.Distinct().Count());
        }

        // ── Spatial part label ────────────────────────────────────────────

        [Test]
        public void PartLabel_BindsNameIdAndStatus_WithCyanLeaderAcrossStates()
        {
            var style = Track(ScriptableObject.CreateInstance<ProcedureBoardStyleSettings>());
            var host  = Track(new GameObject("Labels"));
            var view  = PartLabelView.Create(host.transform, 0.32f, 0.0025f);

            foreach (PartLabelState state in System.Enum.GetValues(typeof(PartLabelState)))
            {
                view.Bind(PartLabelViewModel.Create("CP-102-A", "Cover Plate", state), style, showCode: true);

                Assert.AreEqual("Cover Plate", view.NameText);
                Assert.AreEqual("CP-102-A", view.CodeText);
                Assert.AreEqual(ProcedureText.Badge(state), view.StatusText);
                Assert.AreEqual((Color32)style.focusCyan, (Color32)view.LineColor, "Leader stays cyan whatever the state.");
                Assert.AreEqual((Color32)style.Accent(state), (Color32)view.DotColor);
            }
        }

        [Test]
        public void PartLabel_FallsBackToId_WhenNameMissing_AndHidesCodeOnRequest()
        {
            var host = Track(new GameObject("Labels"));
            var view = PartLabelView.Create(host.transform, 0.32f, 0.0025f);

            view.Bind(PartLabelViewModel.Create("CP-102-A", null, PartLabelState.Current), null, showCode: false);

            Assert.AreEqual("CP-102-A", view.NameText);
            Assert.AreEqual(string.Empty, view.CodeText);
        }

        [Test]
        public void PartLabel_NarrowSerializedWidth_IsFlooredSoBadgeCannotOverlapId()
        {
            var host = Track(new GameObject("Labels"));
            var view = PartLabelView.Create(host.transform, 0.22f, 0.0025f);   // legacy scene value

            Assert.GreaterOrEqual(view.Panel.sizeDelta.x, 320f);
        }

        [Test]
        public void PartLabel_Place_ScalesPanelAndPositionsLeader()
        {
            var host = Track(new GameObject("Labels"));
            var view = PartLabelView.Create(host.transform, 0.32f, 0.0025f);
            var line = view.Root.GetComponent<LineRenderer>();

            view.Place(new Vector3(1, 2, 3), Quaternion.identity, Vector3.zero, 1.5f, 0.0025f);

            Assert.AreEqual(new Vector3(1, 2, 3), line.GetPosition(1));
            Assert.AreEqual(Vector3.zero, line.GetPosition(0));
            Assert.AreEqual(1.5f / PartLabelView.PixelsPerMetre, view.Panel.localScale.x, 1e-6f);
        }

        // ── Authoring validation ──────────────────────────────────────────

        [Test]
        public void Validator_FlagsDuplicateStepIds_AndEmptySteps()
        {
            var def = Phase1ReferenceFixture.CreateOrdered();
            def.steps[0].stepID = "dup"; def.steps[1].stepID = "dup";
            def.steps.Add(new AssemblyStepData { stepIndex = 2 });

            var result = AssemblyDefinitionValidator.Validate(def);

            Assert.IsFalse(result.IsValid);
            Assert.IsTrue(result.Issues.Any(i => i.Severity == ValidationSeverity.Error && i.Message.Contains("stepID 'dup'")));
            Assert.IsTrue(result.Issues.Any(i => i.Severity == ValidationSeverity.Warning && i.Message.Contains("no title or instruction")));
        }

        [Test]
        public void ExistingFixtures_StayValid_WithNewOptionalFields()
        {
            var result = AssemblyDefinitionValidator.Validate(Phase1ReferenceFixture.CreateOrdered());
            Assert.IsTrue(result.IsValid, string.Join("; ", result.Issues.Select(i => i.Message)));
        }

        [Test]
        public void NewStepFields_DefaultSafely_ForLegacyAssets()
        {
            var legacy = new AssemblyStepData { stepIndex = 4, instruction = "x" };

            Assert.IsNotNull(legacy.requiredTools);
            Assert.AreEqual("step-4", legacy.ResolvedStepID);
        }
    }
}
