using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using VRAssemblySDK;
using VRAssemblySDK.Core;
using VRAssemblySDK.Validation;

namespace VRAssemblySDK.Tests
{
    /// <summary>
    /// releasePolicy — what a part does when released outside any socket/tray (UNIVERSALITY_EVALUATION.md #7).
    /// Tests call ApplyReleasePolicy directly (reflection), not through OnPartReleased's frame-deferral coroutine
    /// — same reasoning as elsewhere in this suite: driving real Unity timing synchronously in an edit-mode test
    /// is the wrong thing to fight, when the policy LOGIC itself is what needs covering.
    /// </summary>
    public class PlacementPolicyTests
    {
        private const BindingFlags NonPublic = BindingFlags.NonPublic | BindingFlags.Instance;
        private readonly System.Collections.Generic.List<Object> _cleanup = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup) if (o != null) Object.DestroyImmediate(o);
            _cleanup.Clear();
        }

        private T Track<T>(T o) where T : Object { _cleanup.Add(o); return o; }

        private sealed class FakeInteractor : MonoBehaviour, VRAssemblySDK.Interaction.Backend.IPartInteractor
        {
            public event System.Action Grabbed { add { } remove { } }
            public event System.Action Released { add { } remove { } }
            public event System.Action HoverEntered { add { } remove { } }
            public event System.Action HoverExited { add { } remove { } }
            public bool IsGrabbed => false;
            public bool GrabEnabled { get; set; }
            public Component AsComponent => this;
        }

        private AssemblablePart MakePart(PlacementPolicy policy)
        {
            var go = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
            go.AddComponent<Rigidbody>();
            go.AddComponent<FakeInteractor>();
            var data = Track(ScriptableObject.CreateInstance<AssemblyPartData>());
            data.partID = "Bolt"; data.releasePolicy = policy;
            var part = go.AddComponent<AssemblablePart>();
            typeof(AssemblablePart).GetField("_partData", NonPublic).SetValue(part, data);
            typeof(AssemblablePart).GetMethod("Awake", NonPublic).Invoke(part, null);
            return part;
        }

        private static void Apply(AssemblablePart part) =>
            typeof(AssemblablePart).GetMethod("ApplyReleasePolicy", NonPublic).Invoke(part, null);

        [Test]
        public void Fall_ForcesGravityOn()
        {
            var part = MakePart(PlacementPolicy.Fall);
            var rb = part.GetComponent<Rigidbody>();
            rb.useGravity = false;

            Apply(part);

            Assert.IsTrue(rb.useGravity);
        }

        [Test]
        public void ReturnToStart_RestoresTheAuthoredPose()
        {
            var part = MakePart(PlacementPolicy.ReturnToStart);
            var start = part.transform.position;
            part.transform.position = start + Vector3.up * 5f;   // "dropped" somewhere else

            Apply(part);

            Assert.AreEqual(start, part.transform.position, "ApplyReleasePolicy(ReturnToStart) calls the existing ResetPart path");
        }

        [Test]
        public void ToTray_SeatsThePart_WhenAFreeTraySlotExists()
        {
            var part = MakePart(PlacementPolicy.ToTray);

            var session = Track(new GameObject("Session")).AddComponent<AssemblySessionManager>();
            var trayGO = Track(new GameObject("Tray"));
            trayGO.AddComponent<SphereCollider>().isTrigger = true;
            var trayData = Track(ScriptableObject.CreateInstance<AssemblySocketData>());
            trayData.socketID = "Tray_Bolt"; trayData.acceptsPartID = "Bolt"; trayData.role = SocketRole.Staging;
            var tray = trayGO.AddComponent<AssemblySocket>();
            typeof(AssemblySocket).GetField("_socketData", NonPublic).SetValue(tray, trayData);
            typeof(AssemblySocket).GetMethod("Awake", NonPublic).Invoke(tray, null);
            session.RegisterSocket(tray);
            typeof(AssemblablePart).GetField("_sessionManager", NonPublic).SetValue(part, session);

            Apply(part);

            Assert.AreSame(tray.SnapTransform, part.transform.parent);
            Assert.IsTrue(part.IsLocked, "SeatSilently always locks — matches the pre-assembled-start behaviour it was built for");
        }

        [Test]
        public void ToTray_WarnsAndLeavesThePartAlone_WhenNoTraySlotExists()
        {
            var part = MakePart(PlacementPolicy.ToTray);
            var session = Track(new GameObject("Session")).AddComponent<AssemblySessionManager>();
            typeof(AssemblablePart).GetField("_sessionManager", NonPublic).SetValue(part, session);
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("no free tray/table slot"));

            Apply(part);

            Assert.IsNull(part.transform.parent);
            Assert.IsFalse(part.IsLocked);
        }

        [Test]
        public void Validator_WarnsOnToTray_WithNoStagingSocketDefined()
        {
            var def = Track(ScriptableObject.CreateInstance<AssemblyDefinition>());
            def.assemblyID = "A1";
            var partData = Track(ScriptableObject.CreateInstance<AssemblyPartData>());
            partData.partID = "Bolt"; partData.releasePolicy = PlacementPolicy.ToTray;
            def.parts.Add(partData);

            var result = AssemblyDefinitionValidator.Validate(def);

            Assert.IsTrue(result.Issues.Exists(i => i.Message.Contains("ToTray") && i.Message.Contains("Bolt")));
        }

        [Test]
        public void Validator_AcceptsToTray_WhenAStagingSocketExists()
        {
            var def = Track(ScriptableObject.CreateInstance<AssemblyDefinition>());
            def.assemblyID = "A1";
            var partData = Track(ScriptableObject.CreateInstance<AssemblyPartData>());
            partData.partID = "Bolt"; partData.releasePolicy = PlacementPolicy.ToTray;
            def.parts.Add(partData);
            var socketData = Track(ScriptableObject.CreateInstance<AssemblySocketData>());
            socketData.socketID = "Tray_Bolt"; socketData.acceptsPartID = "Bolt"; socketData.role = SocketRole.Staging;
            def.sockets.Add(socketData);

            var result = AssemblyDefinitionValidator.Validate(def);

            Assert.IsFalse(result.Issues.Exists(i => i.Message.Contains("ToTray")));
        }
    }
}
