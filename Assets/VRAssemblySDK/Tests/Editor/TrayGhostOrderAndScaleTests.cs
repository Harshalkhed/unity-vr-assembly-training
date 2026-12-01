using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using VRAssemblySDK;
using VRAssemblySDK.Core;
using VRAssemblySDK.Interaction.Backend;
using VRAssemblySDK.Interfaces;
using VRAssemblySDK.Visuals.Ghost;

namespace VRAssemblySDK.Tests
{
    /// <summary>
    /// Regression tests for two reported defects:
    ///  1. the tray ghost never showed — a Remove step starts with the part seated/armed (Snapped), which
    ///     used to hide EVERY guide ghost for that part, including the one at its tray slot;
    ///  2. parts changed size when placed — slots parented under a scaled tray were skewed.
    /// </summary>
    public class TrayGhostOrderAndScaleTests
    {
        private readonly List<UnityEngine.Object> _cleanup = new();
        private GhostPreviewSystem _ghosts;

        [TearDown]
        public void TearDown()
        {
            // The ghost system subscribes to a STATIC event; make sure a test never leaks its handler.
            if (_ghosts != null)
                typeof(GhostPreviewSystem).GetMethod("OnDisable", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(_ghosts, null);
            _ghosts = null;

            foreach (var o in _cleanup) if (o != null) UnityEngine.Object.DestroyImmediate(o);
            _cleanup.Clear();
        }

        private T Track<T>(T o) where T : UnityEngine.Object { _cleanup.Add(o); return o; }

        // ── Test doubles ──────────────────────────────────────────────────

        private sealed class FakeInteractor : MonoBehaviour, IPartInteractor
        {
            public event Action Grabbed { add { } remove { } }
            public event Action Released { add { } remove { } }
            public event Action HoverEntered { add { } remove { } }
            public event Action HoverExited { add { } remove { } }
            public bool IsGrabbed => false;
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

        private GhostPreviewSystem MakeGhostSystem()
        {
            _ghosts = Track(new GameObject("Ghosts")).AddComponent<GhostPreviewSystem>();
            typeof(GhostPreviewSystem).GetMethod("OnEnable", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(_ghosts, null);
            return _ghosts;
        }

        // ── Ghost hiding follows the KIND of socket ───────────────────────

        [Test]
        public void TrayGhost_SurvivesThePartBeingSeatedInItsInstallSocket()
        {
            var ghosts = MakeGhostSystem();
            var part = MakePart("part.a");
            ghosts.ShowGuideGhost(part, Vector3.zero, Quaternion.identity, null, stagingTarget: true);
            Assert.IsTrue(ghosts.HasGuideGhost("part.a"));

            part.OnPartSnapped(new FakeSocket(staging: false));   // what seating + arming a Remove step does

            Assert.AreEqual(AssemblyPartStateMachineState(part), StateSnapped);
            Assert.IsTrue(ghosts.HasGuideGhost("part.a"), "The tray ghost must not vanish because the part is in its install socket.");
        }

        [Test]
        public void TrayGhost_HidesWhenThePartIsParkedInATraySlot()
        {
            var ghosts = MakeGhostSystem();
            var part = MakePart("part.a");
            ghosts.ShowGuideGhost(part, Vector3.zero, Quaternion.identity, null, stagingTarget: true);

            part.OnPartSnapped(new FakeSocket(staging: true));

            Assert.IsFalse(ghosts.HasGuideGhost("part.a"), "Once parked, the real part replaces the ghost.");
        }

        [Test]
        public void InstallGhost_StillHidesWhenTheRealPartIsSeated()
        {
            var ghosts = MakeGhostSystem();
            var part = MakePart("part.a");
            ghosts.ShowGuideGhost(part, Vector3.zero, Quaternion.identity);   // install target (default)

            part.OnPartSnapped(new FakeSocket(staging: false));

            Assert.IsFalse(ghosts.HasGuideGhost("part.a"), "Existing behaviour: the install ghost is retired on snap.");
        }

        [Test]
        public void InstallGhost_IsNotHiddenByParkingOnTheTray()
        {
            var ghosts = MakeGhostSystem();
            var part = MakePart("part.a");
            ghosts.ShowGuideGhost(part, Vector3.zero, Quaternion.identity);

            part.OnPartSnapped(new FakeSocket(staging: true));

            Assert.IsTrue(ghosts.HasGuideGhost("part.a"), "Putting a part on the tray does not satisfy an install target.");
        }

        private const string StateSnapped = "Snapped";
        private static string AssemblyPartStateMachineState(AssemblablePart p) => p.CurrentState.ToString();

        // ── Session start signal ──────────────────────────────────────────

        private AssemblySessionManager MakeSession()
        {
            var def = Track(ScriptableObject.CreateInstance<AssemblyDefinition>());
            def.assemblyID = "t";
            var pd = Track(ScriptableObject.CreateInstance<AssemblyPartData>()); pd.partID = "part.a"; pd.displayName = "A";
            def.parts = new List<AssemblyPartData> { pd };
            def.steps = new List<AssemblyStepData> { new AssemblyStepData { stepIndex = 0, instruction = "x", requiredPartIDs = new List<string> { "part.a" } } };
            var s = Track(new GameObject("Session")).AddComponent<AssemblySessionManager>();
            typeof(AssemblySessionManager).GetField("_definition", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(s, def);
            typeof(AssemblySessionManager).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(s, null);
            return s;
        }

        [Test]
        public void SessionBegan_IsRaisedAtTheEndOfBeginSession_AndOnReset()
        {
            var session = MakeSession();
            int began = 0;
            session.OnSessionBegan += () => began++;

            session.BeginSession();
            Assert.AreEqual(1, began);

            session.ResetSession();
            Assert.AreEqual(2, began, "A reset restarts the session, so guides must be told to rebuild.");
        }

        // ── Scale-neutral anchor ──────────────────────────────────────────

        [Test]
        public void PoseFollower_CopiesPositionAndRotation_ButNeverScale()
        {
            var target = Track(new GameObject("Tray")).transform;
            target.position = new Vector3(3f, 1f, -2f);
            target.rotation = Quaternion.Euler(0f, 90f, 0f);
            target.localScale = new Vector3(4f, 0.05f, 2f);            // a stretched cube "table"

            var anchor = Track(new GameObject("Anchor"));
            var follower = anchor.AddComponent<PoseFollower>();
            follower.Target = target;

            Assert.AreEqual(0f, Vector3.Distance(target.position, anchor.transform.position), 1e-5f);
            Assert.AreEqual(0f, Quaternion.Angle(target.rotation, anchor.transform.rotation), 1e-3f);
            var anchorScale = anchor.transform.lossyScale;
            Assert.AreEqual(1f, anchorScale.x, 1e-4f, "The anchor must stay at scale 1 whatever the tray's scale.");
            Assert.AreEqual(1f, anchorScale.y, 1e-4f);
            Assert.AreEqual(1f, anchorScale.z, 1e-4f);

            target.position += Vector3.right;                           // tray moved
            follower.Sync();
            Assert.AreEqual(0f, Vector3.Distance(target.position, anchor.transform.position), 1e-5f);
        }

        [Test]
        public void SlotUnderAnUnscaledAnchor_KeepsAPartsWorldSize_EvenForANonUniformTray()
        {
            var tray = Track(new GameObject("Tray")).transform;
            tray.localScale = new Vector3(4f, 0.05f, 2f);
            tray.rotation = Quaternion.Euler(0f, 30f, 0f);

            var anchor = Track(new GameObject("Anchor")).transform;
            anchor.gameObject.AddComponent<PoseFollower>().Target = tray;
            var slot = new GameObject("Slot").transform;
            slot.SetParent(anchor, false);
            slot.rotation = Quaternion.Euler(20f, 75f, 5f);             // slot pose is independent of the tray's

            var part = Track(GameObject.CreatePrimitive(PrimitiveType.Cube)).transform;
            part.localScale = new Vector3(0.1f, 0.2f, 0.3f);
            Vector3 before = part.lossyScale;

            part.SetParent(slot, worldPositionStays: true);             // what a snap does

            Assert.AreEqual(before.x, part.lossyScale.x, 1e-4f);
            Assert.AreEqual(before.y, part.lossyScale.y, 1e-4f);
            Assert.AreEqual(before.z, part.lossyScale.z, 1e-4f);
        }

        [Test]
        public void SlotUnderTheScaledTrayItself_IsSkewed_WhichIsWhyTheAnchorExists()
        {
            // Documents the defect being fixed: the same slot parented directly to a stretched, rotated tray.
            var tray = Track(new GameObject("Tray")).transform;
            tray.localScale = new Vector3(4f, 0.05f, 2f);
            var slot = new GameObject("Slot").transform;
            slot.SetParent(tray, false);
            slot.rotation = Quaternion.Euler(0f, 45f, 0f);              // rotated relative to the stretched axes
            slot.localScale = new Vector3(1f / 4f, 1f / 0.05f, 1f / 2f); // the old "divide by parent scale" fix

            var s = slot.lossyScale;

            bool unit = Mathf.Abs(s.x - 1f) < 0.01f && Mathf.Abs(s.y - 1f) < 0.01f && Mathf.Abs(s.z - 1f) < 0.01f;
            Assert.IsFalse(unit, "Dividing by the parent's scale cannot give world scale 1 under a rotated non-uniform parent.");
            UnityEngine.Object.DestroyImmediate(slot.gameObject);
        }

        [Test]
        public void Audit_FlagsASocketThatIsNotAtWorldScaleOne()
        {
            var go = Track(new GameObject("BadSocket"));
            go.transform.localScale = new Vector3(2f, 1f, 1f);
            var socket = go.AddComponent<AssemblySocket>();
            var issues = new List<ValidationIssue>();

            AssemblyResetAudit.CheckSockets(new[] { socket }, issues);

            Assert.IsTrue(issues.Any(i => i.Message.Contains("world scale") && i.Message.Contains("change size")),
                string.Join("; ", issues.Select(i => i.Message)));
        }
    }
}
