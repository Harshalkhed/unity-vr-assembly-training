using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using VRAssemblySDK;
using VRAssemblySDK.Core;
using VRAssemblySDK.Visuals.Feedback;

namespace VRAssemblySDK.Tests
{
    /// <summary>
    /// The tray guide: a minimal arrow above a removed part's slot, appearing when the part leaves its
    /// socket and disappearing when it is parked. Driven through the real session events. The visual
    /// result (arrow look, ghost at the slot, XRI snapping into the slot) needs Play Mode / a headset.
    /// </summary>
    public class StagingGuideTests
    {
        private const string PartID = "part.a";
        private readonly List<Object> _cleanup = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup) if (o != null) Object.DestroyImmediate(o);
            _cleanup.Clear();
        }

        private T Track<T>(T o) where T : Object { _cleanup.Add(o); return o; }

        // ── Arrow mesh ────────────────────────────────────────────────────

        [Test]
        public void ArrowMesh_TipAtOrigin_ExtendsUp_AndIsWellFormed()
        {
            var mesh = Track(ArrowMesh.Build(0.045f, 0.026f, 0.055f, 0.007f, 14));

            Assert.AreEqual(Vector3.zero, mesh.vertices[0], "Tip is the origin, so placing it 'drops the arrow onto' the target.");
            Assert.AreEqual(0f, mesh.bounds.min.y, 1e-5f);
            Assert.AreEqual(0.100f, mesh.bounds.max.y, 1e-4f);
            Assert.Greater(mesh.triangles.Length, 0);
            Assert.AreEqual(0, mesh.triangles.Length % 3);
            Assert.IsTrue(mesh.triangles.All(i => i >= 0 && i < mesh.vertexCount), "Every index must reference a vertex.");
            Assert.AreEqual(ArrowMesh.HeadLength + ArrowMesh.ShaftLength, ArrowMesh.Height, 1e-6f);
        }

        [Test]
        public void ArrowMesh_HeadIsWiderThanShaft_ForAMinimalArrowSilhouette()
        {
            var mesh = Track(ArrowMesh.Build(0.045f, 0.026f, 0.055f, 0.007f, 14));

            float headWidth  = mesh.vertices.Where(v => Mathf.Approximately(v.y, 0.045f)).Max(v => v.x);
            float shaftWidth = mesh.vertices.Where(v => Mathf.Approximately(v.y, 0.100f)).Max(v => v.x);

            Assert.Greater(headWidth, shaftWidth * 2f);
        }

        // ── Guide behaviour ───────────────────────────────────────────────

        private AssemblySessionManager MakeSession(bool withSlot, bool stageOnTray)
        {
            var def = Track(ScriptableObject.CreateInstance<AssemblyDefinition>());
            def.assemblyID = "tray.guide";
            def.mode = AssemblyMode.Ordered;

            var part = Track(ScriptableObject.CreateInstance<AssemblyPartData>());
            part.partID = PartID; part.displayName = "Part A";
            def.parts = new List<AssemblyPartData> { part };

            var install = Track(ScriptableObject.CreateInstance<AssemblySocketData>());
            install.socketID = "socket.a"; install.acceptsPartID = PartID;
            def.sockets = new List<AssemblySocketData> { install };
            if (withSlot)
            {
                var tray = Track(ScriptableObject.CreateInstance<AssemblySocketData>());
                tray.socketID = "tray.a"; tray.acceptsPartID = PartID; tray.role = SocketRole.Staging;
                def.sockets.Add(tray);
            }

            def.steps = new List<AssemblyStepData>
            {
                new AssemblyStepData { stepIndex = 0, action = StepAction.Install, instruction = "Install", requiredPartIDs = new List<string> { PartID } },
                new AssemblyStepData { stepIndex = 1, action = StepAction.Remove, instruction = "Remove", requiredPartIDs = new List<string> { PartID }, stageOnTray = stageOnTray }
            };

            var session = Track(new GameObject("Session")).AddComponent<AssemblySessionManager>();
            typeof(AssemblySessionManager).GetField("_definition", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(session, def);
            typeof(AssemblySessionManager).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(session, null);
            session.BeginSession();
            return session;
        }

        private Transform MakePartAndSlot(AssemblySessionManager session, bool withSlot, Vector3 slotPos)
        {
            var partGO = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
            partGO.name = PartID;   // PartID falls back to the object name when there is no part data
            partGO.transform.localScale = Vector3.one * 0.1f;
            partGO.AddComponent<Rigidbody>();
            var part = partGO.AddComponent<AssemblablePart>();
            typeof(AssemblablePart).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(part, null);

            var slotGO = Track(new GameObject("TraySlot_" + PartID));
            slotGO.transform.position = slotPos;
            var attach = new GameObject("XRIAttach").transform;
            attach.SetParent(slotGO.transform, false);
            slotGO.AddComponent<SphereCollider>().isTrigger = true;   // XRI sockets need a trigger
            var socket = slotGO.AddComponent<AssemblySocket>();

            var data = withSlot
                ? session.Definition.sockets.First(s => s.role == SocketRole.Staging)
                : ScriptableObject.CreateInstance<AssemblySocketData>();
            if (!withSlot) { Track(data); data.socketID = "orphan"; }
            typeof(AssemblySocket).GetField("_socketData", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(socket, data);
            session.RegisterSocket(socket);
            return slotGO.transform;
        }

        private StagingGuide MakeGuide(AssemblySessionManager session)
        {
            var guide = Track(new GameObject("Guide")).AddComponent<StagingGuide>();
            typeof(StagingGuide).GetField("_sessionManager", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(guide, session);
            guide.Initialize();
            return guide;
        }

        [Test]
        public void Arrow_AppearsOnceThePartIsRemoved_PointsDownAtTheSlot_AndHidesWhenParked()
        {
            var session = MakeSession(withSlot: true, stageOnTray: true);
            var slot = MakePartAndSlot(session, true, new Vector3(4f, 1f, 0f));
            var guide = MakeGuide(session);

            session.NotifyPartSnapped(PartID, "socket.a");           // installed → Remove step is now current
            Assert.AreEqual(0, guide.ActiveArrowCount, "Nothing to point at while the part is still installed.");

            session.NotifyPartRemoved(PartID, "socket.a");           // pulled out
            Assert.AreEqual(1, guide.ActiveArrowCount);
            Vector3 tip = guide.ArrowTip(PartID).Value;
            Assert.AreEqual(slot.position.x, tip.x, 1e-4f);
            Assert.AreEqual(slot.position.z, tip.z, 1e-4f);
            Assert.Greater(tip.y, slot.position.y, "The arrow hovers ABOVE the slot (tip pointing down at it).");

            session.NotifyPartStaged(PartID, "tray.a");              // parked
            Assert.AreEqual(0, guide.ActiveArrowCount, "Arrow is dismissed once the part is on the tray.");
        }

        [Test]
        public void Arrow_ReturnsIfTheParkedPartIsPickedBackUpDuringTheRemoveStep()
        {
            var session = MakeSession(withSlot: true, stageOnTray: true);
            MakePartAndSlot(session, true, Vector3.zero);
            var guide = MakeGuide(session);
            session.NotifyPartSnapped(PartID, "socket.a");
            session.NotifyPartStaged(PartID, "tray.a");                       // parked while still installed → no arrow
            Assert.AreEqual(0, guide.ActiveArrowCount);

            session.NotifyPartUnstaged(PartID, "tray.a");                     // …lifted off again
            session.NotifyPartRemoved(PartID, "socket.a");

            Assert.AreEqual(1, guide.ActiveArrowCount);
        }

        [Test]
        public void NoArrow_ForAPartWithoutATraySlot()
        {
            // Two parts so removing A does not complete the step; A has NO tray slot.
            var def = Track(ScriptableObject.CreateInstance<AssemblyDefinition>());
            def.mode = AssemblyMode.Ordered;
            var a = Track(ScriptableObject.CreateInstance<AssemblyPartData>()); a.partID = PartID; a.displayName = "A";
            var b = Track(ScriptableObject.CreateInstance<AssemblyPartData>()); b.partID = "part.b"; b.displayName = "B";
            def.parts = new List<AssemblyPartData> { a, b };
            def.sockets = new List<AssemblySocketData>();
            var ids = new List<string> { PartID, "part.b" };
            def.steps = new List<AssemblyStepData>
            {
                new AssemblyStepData { stepIndex = 0, action = StepAction.Install, instruction = "i", requiredPartIDs = new List<string>(ids) },
                new AssemblyStepData { stepIndex = 1, action = StepAction.Remove,  instruction = "r", requiredPartIDs = new List<string>(ids) }
            };
            var session = Track(new GameObject("Session")).AddComponent<AssemblySessionManager>();
            typeof(AssemblySessionManager).GetField("_definition", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(session, def);
            typeof(AssemblySessionManager).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(session, null);
            session.BeginSession();
            var guide = MakeGuide(session);

            session.NotifyPartSnapped(PartID, "s.a");
            session.NotifyPartSnapped("part.b", "s.b");           // step 1 (Remove both) is current
            session.NotifyPartRemoved(PartID, "s.a");             // A out, B still in: the step stays open

            Assert.AreEqual(1, session.CurrentStepIndex, "Precondition: the Remove step is still the current one.");
            Assert.AreEqual(0, guide.ActiveArrowCount, "No slot for A means nothing to point at.");
        }

        [Test]
        public void Arrow_IsClearedOnSessionComplete_AndOnReset()
        {
            var session = MakeSession(withSlot: true, stageOnTray: true);
            MakePartAndSlot(session, true, Vector3.zero);
            var guide = MakeGuide(session);
            session.NotifyPartSnapped(PartID, "socket.a");
            session.NotifyPartRemoved(PartID, "socket.a");
            Assert.AreEqual(1, guide.ActiveArrowCount);

            session.NotifyPartStaged(PartID, "tray.a");    // step (and session) complete
            Assert.AreEqual(0, guide.ActiveArrowCount);
            Assert.IsTrue(session.IsComplete);

            session.ResetSession();
            Assert.AreEqual(0, guide.ActiveArrowCount, "A reset starts from the installed state: nothing to point at.");
        }

        [Test]
        public void Initialize_IsIdempotent_AndDoesNotDuplicateSubscriptions()
        {
            var session = MakeSession(withSlot: true, stageOnTray: true);
            MakePartAndSlot(session, true, Vector3.zero);
            var guide = MakeGuide(session);
            guide.Initialize(); guide.Initialize();

            session.NotifyPartSnapped(PartID, "socket.a");
            session.NotifyPartRemoved(PartID, "socket.a");

            Assert.AreEqual(1, guide.ActiveArrowCount);
        }
    }
}
