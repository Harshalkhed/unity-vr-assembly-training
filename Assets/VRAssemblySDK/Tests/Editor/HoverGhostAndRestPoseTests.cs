using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using VRAssemblySDK;
using VRAssemblySDK.Core;
using VRAssemblySDK.Interaction.Backend;
using VRAssemblySDK.Interfaces;
using VRAssemblySDK.StateMachine;
using VRAssemblySDK.Visuals;
using VRAssemblySDK.Visuals.Ghost;

namespace VRAssemblySDK.Tests
{
    /// <summary>
    /// Regression tests for: (1) a stray second ghost at the world origin when a part nears its socket
    /// (the hover ghost was never placed — nothing set PartInteractionBridge.PendingSocket and the
    /// GhostScoreUpdater that used it was not even in the scene), and (2) a part parked on a tray slot keeping
    /// the orientation the player released it in instead of the slot's.
    /// </summary>
    public class HoverGhostAndRestPoseTests
    {
        private readonly List<UnityEngine.Object> _cleanup = new();
        private GhostPreviewSystem _ghosts;

        [TearDown]
        public void TearDown()
        {
            if (_ghosts != null)
                typeof(GhostPreviewSystem).GetMethod("OnDisable", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(_ghosts, null);
            _ghosts = null;
            foreach (var o in _cleanup) if (o != null) UnityEngine.Object.DestroyImmediate(o);
            _cleanup.Clear();
        }

        private T Track<T>(T o) where T : UnityEngine.Object { _cleanup.Add(o); return o; }

        private sealed class FakeInteractor : MonoBehaviour, IPartInteractor
        {
            public event Action Grabbed { add { } remove { } }
            public event Action Released { add { } remove { } }
            public event Action HoverEntered { add { } remove { } }
            public event Action HoverExited { add { } remove { } }
            public bool IsGrabbed { get; set; }
            public bool GrabEnabled { get; set; }
            public Component AsComponent => this;
        }

        private sealed class FakeSocket : ISocket
        {
            public bool IsStaging { get; }
            public FakeSocket(bool staging) { IsStaging = staging; }
            public string SocketID => "fake";
            public string AcceptsPartID => "";
            public bool IsOccupied => false;
            public bool IsEnabled => true;
            public Transform SnapTransform => null;
            public IAssemblable Occupant => null;
            public bool CanAccept(IAssemblable part) => true;
            public void AcceptPart(IAssemblable part) { }
            public void ReleasePart(bool beingGrabbed = false) { }
            public void SetEnabled(bool enabled) { }
        }

        private AssemblablePart MakePart(string name)
        {
            var go = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
            go.name = name;
            go.AddComponent<Rigidbody>();
            go.AddComponent<FakeInteractor>();
            var part = go.AddComponent<AssemblablePart>();
            typeof(AssemblablePart).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(part, null);
            return part;
        }

        private AssemblySocket MakeSocket(string socketID, string acceptsPartID, SocketRole role, Vector3 pos, Quaternion rot)
        {
            var go = Track(new GameObject("Socket_" + socketID));
            go.transform.SetPositionAndRotation(pos, rot);
            go.AddComponent<SphereCollider>().isTrigger = true;
            var socket = go.AddComponent<AssemblySocket>();
            var data = Track(ScriptableObject.CreateInstance<AssemblySocketData>());
            data.socketID = socketID; data.acceptsPartID = acceptsPartID; data.role = role;
            typeof(AssemblySocket).GetField("_socketData", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(socket, data);
            return socket;
        }

        private GhostPreviewSystem MakeGhostSystem()
        {
            _ghosts = Track(new GameObject("Ghosts")).AddComponent<GhostPreviewSystem>();
            typeof(GhostPreviewSystem).GetMethod("OnEnable", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(_ghosts, null);
            return _ghosts;
        }

        private static void TickGhosts(GhostPreviewSystem g) =>
            typeof(GhostPreviewSystem).GetMethod("Update", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(g, null);

        // ── PartInteractionBridge ─────────────────────────────────────────

        [Test]
        public void Bridge_ReportsTheHoveredSocket_OnlyWhileHovering()
        {
            var part = MakePart("part.a");
            var bridge = part.gameObject.AddComponent<PartInteractionBridge>();
            var socket = MakeSocket("s", "part.a", SocketRole.Install, Vector3.zero, Quaternion.identity);

            Assert.IsNull(bridge.PendingSocket);

            part.OnPartGrabbed();
            part.NotifyEnterSocketRange(socket);
            Assert.AreSame(socket, bridge.PendingSocket, "Previously nothing ever set this, so every consumer saw null.");

            part.NotifyExitSocketRange(socket);
            Assert.IsNull(bridge.PendingSocket);
        }

        // ── Hover ghost placement ─────────────────────────────────────────

        [Test]
        public void HoverGhost_AppearsAtTheSocket_NotAtTheWorldOrigin()
        {
            var ghosts = MakeGhostSystem();
            var part = MakePart("part.a");
            var socket = MakeSocket("s", "part.a", SocketRole.Install, new Vector3(5f, 2f, -3f), Quaternion.Euler(0f, 40f, 0f));

            part.OnPartGrabbed();
            part.NotifyEnterSocketRange(socket);       // → HoveringSocket → hover ghost

            var ghost = ghosts.GetHoverGhostTransform("part.a");
            Assert.IsNotNull(ghost, "A hover ghost should appear near the socket.");
            Assert.AreEqual(0f, Vector3.Distance(ghost.position, socket.SnapTransform.position), 1e-4f,
                "The ghost must be AT the socket — not at (0,0,0), where an unplaced ghost used to sit.");
            Assert.AreEqual(0f, Quaternion.Angle(ghost.rotation, socket.SnapTransform.rotation), 1e-3f);
        }

        [Test]
        public void HoverGhost_FollowsTheSocket_WithoutGhostScoreUpdater()
        {
            var ghosts = MakeGhostSystem();
            var part = MakePart("part.a");
            var socket = MakeSocket("s", "part.a", SocketRole.Install, Vector3.zero, Quaternion.identity);
            part.OnPartGrabbed();
            part.NotifyEnterSocketRange(socket);

            socket.transform.position = new Vector3(1f, 1f, 1f);
            TickGhosts(ghosts);

            Assert.AreEqual(0f, Vector3.Distance(new Vector3(1f, 1f, 1f), ghosts.GetHoverGhostTransform("part.a").position), 1e-4f);
        }

        [Test]
        public void HoverGhost_ReplacesTheGuideGhostForTheSameTarget_SoOnlyOneIsDrawn()
        {
            var ghosts = MakeGhostSystem();
            var part = MakePart("part.a");
            var socket = MakeSocket("s", "part.a", SocketRole.Install, new Vector3(2f, 0f, 0f), Quaternion.identity);
            ghosts.ShowGuideGhost(part, socket.SnapTransform.position, socket.SnapTransform.rotation);
            Assert.IsTrue(ghosts.IsGuideGhostVisible("part.a"));

            part.OnPartGrabbed();
            part.NotifyEnterSocketRange(socket);

            Assert.IsNotNull(ghosts.GetHoverGhostTransform("part.a"));
            Assert.IsFalse(ghosts.IsGuideGhostVisible("part.a"), "Two ghosts at one target would stack — the hover ghost stands in for the guide.");

            part.NotifyExitSocketRange(socket);                        // moved away again
            Assert.IsNull(ghosts.GetHoverGhostTransform("part.a"));
            Assert.IsTrue(ghosts.IsGuideGhostVisible("part.a"), "The guide ghost comes back when the hover ghost goes.");
        }

        [Test]
        public void HoverGhost_IsNotShown_WhenThePartHasNoTargetSocket()
        {
            var ghosts = MakeGhostSystem();
            var part = MakePart("part.a");     // never hovered a socket → CurrentSocket is null

            typeof(GhostPreviewSystem).GetMethod("HandlePartStateChanged", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(ghosts, new object[] { part, AssemblyPartState.Grabbed, AssemblyPartState.HoveringSocket });

            Assert.IsNull(ghosts.GetHoverGhostTransform("part.a"), "No target means no ghost — never one parked at the origin.");
        }

        // ── Tray rest pose ────────────────────────────────────────────────

        private static void Late(AssemblablePart p) =>
            typeof(AssemblablePart).GetMethod("LateUpdate", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(p, null);

        [Test]
        public void ParkedPart_IsHeldToTheSlotOrientation_NotTheWayItWasLeft()
        {
            var part = MakePart("part.a");
            var snap = Track(new GameObject("SnapTransform")).transform;
            snap.rotation = Quaternion.Euler(0f, 90f, 0f);
            part.transform.SetParent(snap, worldPositionStays: false);          // what FinalizeSnap leaves behind
            part.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);

            part.OnPartSnapped(new FakeSocket(staging: true));
            Assert.IsTrue(part.IsHeldAtRestPose);

            part.transform.localRotation = Quaternion.Euler(35f, 10f, 70f);      // drift / the way the player let go
            part.transform.hasChanged = true;
            Late(part);

            Assert.AreEqual(0f, Quaternion.Angle(snap.rotation, part.transform.rotation), 1e-3f,
                "A parked part must keep the slot's orientation.");
        }

        [Test]
        public void ParkedPart_IsReleasedFromTheHold_WhenPickedUp()
        {
            var part = MakePart("part.a");
            var snap = Track(new GameObject("SnapTransform")).transform;
            part.transform.SetParent(snap, worldPositionStays: false);
            part.OnPartSnapped(new FakeSocket(staging: true));
            Assert.IsTrue(part.IsHeldAtRestPose);

            part.OnPartGrabbed();

            Assert.IsFalse(part.IsHeldAtRestPose);
            part.transform.localRotation = Quaternion.Euler(0f, 123f, 0f);
            part.transform.hasChanged = true;
            Late(part);
            Assert.AreEqual(123f, part.transform.localEulerAngles.y, 1e-2f, "The hand owns the pose once it is picked up.");
        }

        [Test]
        public void ParkedPart_HoldStopsWhenAHandGrabsIt_EvenBeforeTheGrabEventIsProcessed()
        {
            var part = MakePart("part.a");
            var snap = Track(new GameObject("SnapTransform")).transform;
            part.transform.SetParent(snap, worldPositionStays: false);
            part.OnPartSnapped(new FakeSocket(staging: true));

            part.GetComponent<FakeInteractor>().IsGrabbed = true;
            part.transform.localRotation = Quaternion.Euler(0f, 60f, 0f);
            part.transform.hasChanged = true;
            Late(part);

            Assert.IsFalse(part.IsHeldAtRestPose);
            Assert.AreEqual(60f, part.transform.localEulerAngles.y, 1e-2f);
        }

        [Test]
        public void InstallSocket_DoesNotCaptureTheTrayRestPose()
        {
            var part = MakePart("part.a");
            var snap = Track(new GameObject("SnapTransform")).transform;
            part.transform.SetParent(snap, worldPositionStays: false);

            part.OnPartSnapped(new FakeSocket(staging: false));

            Assert.IsFalse(part.IsHeldAtRestPose);
        }

        // ── Socket coverage audit ─────────────────────────────────────────

        private static List<ValidationIssue> Coverage(params AssemblySocket[] sockets)
        {
            var issues = new List<ValidationIssue>();
            AssemblyResetAudit.CheckSocketCoverage(sockets, issues);
            return issues;
        }

        [Test]
        public void Audit_FlagsTwoInstallSocketsForOnePart_AsDuplicateTargets()
        {
            var a = MakeSocket("s1", "part.a", SocketRole.Install, Vector3.zero, Quaternion.identity);
            var b = MakeSocket("s2", "part.a", SocketRole.Install, Vector3.one, Quaternion.identity);

            var issues = Coverage(a, b);

            Assert.IsTrue(issues.Any(i => i.Message.Contains("2 install sockets") && i.Message.Contains("two ghosts")),
                string.Join("; ", issues.Select(i => i.Message)));
        }

        [Test]
        public void Audit_DoesNotTreatAnInstallSocketAndItsTraySlotAsDuplicates()
        {
            var install = MakeSocket("s1", "part.a", SocketRole.Install, Vector3.zero, Quaternion.identity);
            var tray = MakeSocket("tray.a", "part.a", SocketRole.Staging, Vector3.one, Quaternion.identity);

            Assert.IsEmpty(Coverage(install, tray));
        }

        [Test]
        public void Audit_FlagsAnOpenSocketThatAcceptsAnyPart()
        {
            var open = MakeSocket("open", "", SocketRole.Install, Vector3.zero, Quaternion.identity);

            var issues = Coverage(open);

            Assert.IsTrue(issues.Any(i => i.Message.Contains("accepts ANY part")));
        }

        [Test]
        public void Audit_FlagsAPlainXriSocketThatIsNotAnAssemblySocket()
        {
            var go = Track(new GameObject("LeftoverSocket"));
            go.AddComponent<SphereCollider>().isTrigger = true;
            go.AddComponent<XRSocketInteractor>();

            var issues = AssemblyResetAudit.Run(null);

            Assert.IsTrue(issues.Any(i => i.Message.Contains("XRSocketInteractor with no AssemblySocket") && i.Message.Contains("LeftoverSocket")),
                string.Join("; ", issues.Select(i => i.Message)));
        }
    }
}
