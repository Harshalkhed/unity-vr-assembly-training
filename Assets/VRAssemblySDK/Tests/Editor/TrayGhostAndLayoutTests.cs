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
using VRAssemblySDK.Visuals.Ghost;

namespace VRAssemblySDK.Tests
{
    /// <summary>
    /// Regression coverage for: tray/table staging of removed parts, ghost material
    /// validation (the "all white ghosts" case), and Procedure Board tile text never
    /// running under the status badge. EditMode only — physics, XRI snapping and the
    /// reset scatter behaviour need Play Mode / a device (see the implementation report).
    /// </summary>
    public class TrayGhostAndLayoutTests
    {
        private readonly List<Object> _cleanup = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup) if (o != null) Object.DestroyImmediate(o);
            _cleanup.Clear();
        }

        private T Track<T>(T o) where T : Object { _cleanup.Add(o); return o; }

        // ── Definition helpers ────────────────────────────────────────────

        private const string PartA = "part.a";

        /// <summary>Step 0: install A. Step 1: remove A (optionally requiring the tray).</summary>
        private AssemblyDefinition InstallThenRemove(bool stageOnTray, bool withStagingSlot)
        {
            var def = Track(ScriptableObject.CreateInstance<AssemblyDefinition>());
            def.assemblyID = "tray.test";
            def.mode = AssemblyMode.Ordered;

            var part = Track(ScriptableObject.CreateInstance<AssemblyPartData>());
            part.partID = PartA; part.displayName = "Part A";
            def.parts = new List<AssemblyPartData> { part };

            var install = Track(ScriptableObject.CreateInstance<AssemblySocketData>());
            install.socketID = "socket.a"; install.acceptsPartID = PartA;
            def.sockets = new List<AssemblySocketData> { install };

            if (withStagingSlot)
            {
                var tray = Track(ScriptableObject.CreateInstance<AssemblySocketData>());
                tray.socketID = "tray.a"; tray.acceptsPartID = PartA; tray.role = SocketRole.Staging;
                def.sockets.Add(tray);
            }

            def.steps = new List<AssemblyStepData>
            {
                new AssemblyStepData { stepIndex = 0, action = StepAction.Install, instruction = "Install A", requiredPartIDs = new List<string> { PartA } },
                new AssemblyStepData { stepIndex = 1, action = StepAction.Remove,  instruction = "Remove A",  requiredPartIDs = new List<string> { PartA }, stageOnTray = stageOnTray }
            };
            return def;
        }

        private AssemblySessionManager StartSession(AssemblyDefinition def)
        {
            var session = Track(new GameObject("Session")).AddComponent<AssemblySessionManager>();
            typeof(AssemblySessionManager).GetField("_definition", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(session, def);
            // Awake ran (or not) before the definition was assigned; run it explicitly so validation + registry build happen.
            typeof(AssemblySessionManager).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(session, null);
            session.BeginSession();
            return session;
        }

        // ── Tray staging: step completion ─────────────────────────────────

        [Test]
        public void RemoveStep_WithoutStageOnTray_CompletesOnRemoval_AsBefore()
        {
            var session = StartSession(InstallThenRemove(stageOnTray: false, withStagingSlot: false));
            session.NotifyPartSnapped(PartA, "socket.a");
            Assert.AreEqual(1, session.CurrentStepIndex);

            session.NotifyPartRemoved(PartA, "socket.a");

            Assert.IsTrue(session.IsComplete, "Existing behaviour: removal alone finishes a Remove step.");
        }

        [Test]
        public void RemoveStep_WithStageOnTray_WaitsUntilPartIsParked()
        {
            var session = StartSession(InstallThenRemove(stageOnTray: true, withStagingSlot: true));
            session.NotifyPartSnapped(PartA, "socket.a");

            session.NotifyPartRemoved(PartA, "socket.a");
            Assert.IsFalse(session.IsComplete, "Pulled out but not on the tray yet — the step must stay open.");
            Assert.AreEqual(1, session.CurrentStepIndex);

            session.NotifyPartStaged(PartA, "tray.a");

            Assert.IsTrue(session.IsPartStaged(PartA));
            Assert.IsTrue(session.IsComplete);
        }

        [Test]
        public void StageBeforeRemoval_DoesNotCompleteTheStep()
        {
            var session = StartSession(InstallThenRemove(stageOnTray: true, withStagingSlot: true));
            session.NotifyPartSnapped(PartA, "socket.a");

            session.NotifyPartStaged(PartA, "tray.a");   // still installed as far as the session knows

            Assert.IsFalse(session.IsComplete, "Removal AND staging are both required.");
        }

        [Test]
        public void PickingPartBackOffTray_UnstagesIt()
        {
            var session = StartSession(InstallThenRemove(stageOnTray: true, withStagingSlot: true));
            session.NotifyPartStaged(PartA, "tray.a");
            Assert.IsTrue(session.IsPartStaged(PartA));

            session.NotifyPartUnstaged(PartA, "tray.a");

            Assert.IsFalse(session.IsPartStaged(PartA));
        }

        [Test]
        public void BeginSession_ClearsStagedParts()
        {
            var session = StartSession(InstallThenRemove(stageOnTray: true, withStagingSlot: true));
            session.NotifyPartStaged(PartA, "tray.a");

            session.BeginSession();   // what ResetSession ends with

            Assert.IsFalse(session.IsPartStaged(PartA));
        }

        [Test]
        public void DoubleStagingNotification_IsIgnored()
        {
            var session = StartSession(InstallThenRemove(stageOnTray: true, withStagingSlot: true));
            int advances = 0;
            session.OnStepAdvanced += (_, __, ___) => advances++;
            session.NotifyPartSnapped(PartA, "socket.a");
            session.NotifyPartRemoved(PartA, "socket.a");
            advances = 0;

            session.NotifyPartStaged(PartA, "tray.a");
            session.NotifyPartStaged(PartA, "tray.a");

            Assert.AreEqual(1, advances);
        }

        // ── Tray staging: authoring validation ────────────────────────────

        [Test]
        public void Validator_StageOnTrayWithoutSlot_IsAnError()
        {
            var result = AssemblyDefinitionValidator.Validate(InstallThenRemove(stageOnTray: true, withStagingSlot: false));

            Assert.IsFalse(result.IsValid);
            Assert.IsTrue(result.Issues.Any(i => i.Severity == ValidationSeverity.Error && i.Message.Contains("no tray/table slot")));
        }

        [Test]
        public void Validator_StageOnTrayWithSlot_IsValid()
        {
            var result = AssemblyDefinitionValidator.Validate(InstallThenRemove(stageOnTray: true, withStagingSlot: true));

            Assert.IsTrue(result.IsValid, string.Join("; ", result.Issues.Select(i => i.Message)));
        }

        [Test]
        public void Validator_StageOnTrayOnInstallStep_WarnsItIsIgnored()
        {
            var def = InstallThenRemove(stageOnTray: false, withStagingSlot: true);
            def.steps[0].stageOnTray = true;

            var result = AssemblyDefinitionValidator.Validate(def);

            Assert.IsTrue(result.Issues.Any(i => i.Severity == ValidationSeverity.Warning && i.Message.Contains("not a Remove step")));
        }

        [Test]
        public void SocketData_DefaultsToInstall_ForExistingAssets()
        {
            var data = Track(ScriptableObject.CreateInstance<AssemblySocketData>());

            Assert.AreEqual(SocketRole.Install, data.role);
            Assert.IsFalse(new AssemblyStepData().stageOnTray);
        }

        // ── Ghost materials ───────────────────────────────────────────────

        [Test]
        public void GhostMaterial_OpaqueModelMaterial_IsRejected()
        {
            var opaque = Track(new Material(Shader.Find("Standard")));   // what a model's own material looks like

            Assert.IsFalse(GhostMaterialUtility.IsTransparent(opaque));
            Assert.IsFalse(GhostMaterialUtility.IsTransparent(null));
        }

        [Test]
        public void GhostMaterial_GeneratedFallback_IsTransparentAndTinted()
        {
            var tint = new Color(0.25f, 0.85f, 1f, 0.35f);
            var m = Track(GhostMaterialUtility.CreateFallback(tint, "test"));

            Assert.IsTrue(GhostMaterialUtility.IsTransparent(m));
            Assert.GreaterOrEqual(m.renderQueue, (int)UnityEngine.Rendering.RenderQueue.Transparent);
            Color c = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : m.GetColor("_Color");
            Assert.AreEqual((Color32)tint, (Color32)c, "Tint must be applied, not left at the shader's default white.");
        }

        // ── Tile text never runs under the badge ──────────────────────────

        [Test]
        public void TileTitle_EndsBeforeTheStatusBadge_AndShrinksInsteadOfOverflowing()
        {
            var go = Track(new GameObject("Board"));
            var c = go.AddComponent<ProcedureBoardController>();
            c.EnsureBuilt();
            var tile = c.TileList._tileTemplate;

            // Both rects anchor to the tile's right edge, so their offsets compare directly.
            float titleRight = tile._title.rectTransform.offsetMax.x;
            float badgeLeft  = tile._badgeBackground.rectTransform.offsetMin.x;

            Assert.Less(titleRight, badgeLeft, "Title box must stop before the badge starts.");
            Assert.IsTrue(tile._title.resizeTextForBestFit, "Long titles shrink to fit.");
            Assert.AreEqual(HorizontalWrapMode.Wrap, tile._title.horizontalOverflow, "Never spill sideways under the badge.");
            Assert.IsTrue(tile._preview.resizeTextForBestFit);
        }

        [Test]
        public void LongTitle_DoesNotThrow_AndTileStillBinds()
        {
            var go = Track(new GameObject("Board"));
            var c = go.AddComponent<ProcedureBoardController>();
            var def = Track(ScriptableObject.CreateInstance<AssemblyDefinition>());
            def.mode = AssemblyMode.Ordered;
            def.steps = new List<AssemblyStepData>
            {
                new AssemblyStepData
                {
                    stepIndex = 0,
                    title = "Remove the primary hydraulic manifold retaining bolts and set them aside in order",
                    instruction = new string('x', 300)
                }
            };

            Assert.DoesNotThrow(() => c.Present(def, 0, false));
            Assert.AreEqual(1, c.TileList.TileCount);
            Assert.AreEqual("ACTIVE", c.TileList.GetTile(0).BadgeText);
        }
    }
}
