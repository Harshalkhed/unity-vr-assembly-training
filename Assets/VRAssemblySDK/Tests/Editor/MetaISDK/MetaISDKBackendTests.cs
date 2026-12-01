using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Oculus.Interaction;
using UnityEngine;
using VRAssemblySDK.Core;
using VRAssemblySDK.Interaction.Backend.MetaISDK;

namespace VRAssemblySDK.Tests
{
    /// <summary>
    /// The Meta ISDK backends' own logic: pointer-count edges, part resolution, acceptance, attach pose, and which
    /// interactables grab-gating touches. ISDK's runtime (interactor ticking, registries, Start-time asserts) does not
    /// run in edit mode, so the live grab/snap round trip is a Play-mode / headset check, not covered here.
    /// </summary>
    public class MetaISDKBackendTests
    {
        private readonly List<Object> _cleanup = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup) if (o != null) Object.DestroyImmediate(o);
            _cleanup.Clear();
        }

        private GameObject Go(string name, Transform parent = null)
        {
            var go = new GameObject(name);
            if (parent != null) go.transform.SetParent(parent, false);
            else _cleanup.Add(go);
            return go;
        }

        private static void Start(Object target) =>
            target.GetType().GetMethod("Start", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(target, null);

        // ── PointerCountTracker ─────────────────────────────────────────────

        private static List<string> Record(PointerCountTracker t)
        {
            var log = new List<string>();
            t.HoverEntered += () => log.Add("hover");
            t.Selected     += () => log.Add("select");
            t.Unselected   += () => log.Add("unselect");
            t.HoverExited  += () => log.Add("unhover");
            return log;
        }

        [Test]
        public void Tracker_HoverGrabReleaseUnhover_RaisesEachEdgeOnceInOrder()
        {
            var t = new PointerCountTracker();
            var log = Record(t);

            t.Update(1, 0); t.Update(1, 1); t.Update(1, 0); t.Update(0, 0);

            CollectionAssert.AreEqual(new[] { "hover", "select", "unselect", "unhover" }, log);
        }

        [Test]
        public void Tracker_SecondHand_DoesNotReraise_AndReleaseWaitsForTheLastOne()
        {
            var t = new PointerCountTracker();
            var log = Record(t);

            t.Update(1, 0); t.Update(2, 0); t.Update(2, 1); t.Update(2, 2); t.Update(2, 1);

            CollectionAssert.AreEqual(new[] { "hover", "select" }, log);
            Assert.IsTrue(t.IsSelected, "one hand still holds the part");
        }

        [Test]
        public void Tracker_CancelDroppingBothAtOnce_UnselectsBeforeUnhovering()
        {
            var t = new PointerCountTracker();
            t.Update(1, 1);
            var log = Record(t);

            t.Update(0, 0);

            CollectionAssert.AreEqual(new[] { "unselect", "unhover" }, log);
        }

        // ── ISDKSocketBackend ────────────────────────────────────────────────

        private ISDKSocketBackend Socket() => Go("Socket").AddComponent<ISDKSocketBackend>();

        [Test]
        public void SocketFilter_FailsClosed_BeforeAPredicateIsInstalled()
        {
            var part = Go("Part").AddComponent<AssemblablePart>();
            Assert.IsFalse(Socket().Filter(part.gameObject));
        }

        [Test]
        public void SocketFilter_PassesTheOwningPart_ForAnInteractorOnAChildObject()
        {
            var part = Go("Part").AddComponent<AssemblablePart>();
            var interactor = Go("SnapInteractor", part.transform);
            var socket = Socket();
            Component seen = null;
            socket.SetAcceptancePredicate(c => { seen = c; return true; });

            Assert.IsTrue(socket.Filter(interactor));
            Assert.AreSame(part, seen);
        }

        [Test]
        public void SocketFilter_NestedPart_ResolvesToTheInnerPart_NotTheOneItIsSnappedInto()
        {
            var outer = Go("Outer").AddComponent<AssemblablePart>();
            var inner = Go("Inner", Go("OuterSocket", outer.transform).transform);
            var innerPart = inner.AddComponent<AssemblablePart>();
            var interactor = Go("SnapInteractor", inner.transform);

            Assert.AreSame(innerPart, ISDKSocketBackend.ResolvePart(interactor));
        }

        [Test]
        public void SocketFilter_RejectsAnInteractorThatBelongsToNoPart_EvenIfThePredicateWouldAllow()
        {
            var socket = Socket();
            socket.SetAcceptancePredicate(_ => true);

            Assert.IsFalse(socket.Filter(Go("Stray")));
        }

        [Test]
        public void SocketFilter_ReturnsWhateverThePredicateDecides()
        {
            var part = Go("Part").AddComponent<AssemblablePart>();
            var socket = Socket();
            socket.SetAcceptancePredicate(_ => false);

            Assert.IsFalse(socket.Filter(part.gameObject));
        }

        [Test]
        public void SocketSnapPose_IsTheAttachTransform_ElseTheSocketItself()
        {
            var socket = Socket();
            socket.transform.position = new Vector3(1, 2, 3);

            Assert.IsTrue(socket.SnapPoseForElement(0, default, out var pose));
            Assert.AreEqual(new Vector3(1, 2, 3), pose.position);

            var attach = Go("Attach", socket.transform);
            attach.transform.localPosition = new Vector3(0, 0.5f, 0);
            attach.transform.localRotation = Quaternion.Euler(0, 90, 0);
            socket.AttachTransform = attach.transform;

            socket.SnapPoseForElement(0, default, out pose);
            Assert.AreEqual(attach.transform.position, pose.position);
            Assert.That(Quaternion.Angle(attach.transform.rotation, pose.rotation), Is.LessThan(0.01f));
        }

        // ── Real AssemblySocket on the Meta backend ──────────────────────────

        private static void Awake(Object target) =>
            target.GetType().GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(target, null);

        private AssemblablePart PartWithID(string id)
        {
            var data = ScriptableObject.CreateInstance<AssemblyPartData>();
            _cleanup.Add(data);
            data.partID = id;
            var part = Go(id).AddComponent<AssemblablePart>();
            typeof(AssemblablePart).GetField("_partData", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(part, data);
            return part;
        }

        // On XRI the wizard's SocketTagFilter also gates by tag; ISDK never consults XRI filters, so on a Meta socket
        // the ONLY thing keeping a wrong part out is acceptsPartID via AssemblySocket.CanAccept → this backend's filter.
        [Test]
        public void RealAssemblySocket_OnTheMetaBackend_AcceptsOnlyItsOwnPart()
        {
            var socketGO = Go("Socket_Bolt");
            var backend = socketGO.AddComponent<ISDKSocketBackend>();
            var socket = socketGO.AddComponent<AssemblySocket>();
            var data = ScriptableObject.CreateInstance<AssemblySocketData>();
            _cleanup.Add(data);
            data.socketID = "Socket_Bolt"; data.acceptsPartID = "Bolt";
            typeof(AssemblySocket).GetField("_socketData", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(socket, data);

            Awake(backend);   // binds the SnapInteractable (SocketEnabled reads it)
            Awake(socket);    // picks the Meta backend through the seam and installs its acceptance predicate

            Assert.IsTrue(backend.Filter(PartWithID("Bolt").gameObject), "its own part");
            Assert.IsFalse(backend.Filter(PartWithID("Cover").gameObject), "any other part must be refused");
        }

        // ── ISDKPartBackend grab gating ──────────────────────────────────────

        private (ISDKPartBackend outer, GrabInteractable outerGrab, SnapInteractable subSocket, GrabInteractable nestedGrab) Assembly()
        {
            var outer = Go("Outer").AddComponent<ISDKPartBackend>();
            var outerGrab = Go("ISDK_Grab", outer.transform).AddComponent<GrabInteractable>();
            var subSocket = Go("SubSocket", outer.transform).AddComponent<SnapInteractable>();

            // A part already snapped into the outer part's socket is nested under it, with its own grab handle.
            var nested = Go("Nested", subSocket.transform).AddComponent<ISDKPartBackend>();
            var nestedGrab = Go("ISDK_Grab", nested.transform).AddComponent<GrabInteractable>();
            return (outer, outerGrab, subSocket, nestedGrab);
        }

        [Test]
        public void GrabGating_DisablesOnlyThisPartsGrabHandles_NotItsSocketsOrNestedParts()
        {
            var (outer, outerGrab, subSocket, nestedGrab) = Assembly();
            Start(outer);

            outer.GrabEnabled = false;

            Assert.IsFalse(outerGrab.enabled);
            Assert.IsTrue(subSocket.enabled, "a socket ON the part is for other parts — gating this part must not close it");
            Assert.IsTrue(nestedGrab.enabled, "a part snapped into this one has its own gate");

            outer.GrabEnabled = true;
            Assert.IsTrue(outerGrab.enabled);
        }

        [Test]
        public void GrabGating_SetBeforeStart_IsAppliedOnceInteractablesAreKnown()
        {
            var (outer, outerGrab, _, _) = Assembly();

            outer.GrabEnabled = false;
            Assert.IsTrue(outerGrab.enabled, "not resolved yet — nothing touched");

            Start(outer);
            Assert.IsFalse(outerGrab.enabled);
            Assert.IsFalse(outer.GrabEnabled);
        }

        [Test]
        public void GrabGating_DefaultEnabled_LeavesAuthorDisabledHandlesAlone()
        {
            var (outer, outerGrab, _, _) = Assembly();
            outerGrab.enabled = false;

            Start(outer);

            Assert.IsFalse(outerGrab.enabled);
        }
    }
}
