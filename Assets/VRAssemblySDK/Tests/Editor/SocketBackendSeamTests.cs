using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using VRAssemblySDK;
using VRAssemblySDK.Core;
using VRAssemblySDK.Interaction.Backend;
using VRAssemblySDK.Interfaces;
using VRAssemblySDK.StateMachine;

namespace VRAssemblySDK.Tests
{
    /// <summary>
    /// AssemblySocket talks only to ISocketBackend (UNIVERSALITY_EVALUATION.md #5). Exercised through a fake
    /// backend rather than a real XRSocketInteractor — XRI component behaviour (socketActive, select filters)
    /// is unreliable to drive synchronously in edit-mode tests (see SafetyGateTests history); the fake proves
    /// AssemblySocket's OWN wiring (predicate installed, events forwarded, enable/disable and ForceRelease
    /// proxied) without depending on that. FinalizeSnap's end-of-frame coroutine is not run here either, for the
    /// same reason every other test in this suite avoids it — AcceptPart sets _occupant synchronously before
    /// starting it, which is enough to prove the backend→socket wiring.
    /// </summary>
    public class SocketBackendSeamTests
    {
        private const BindingFlags NonPublic = BindingFlags.NonPublic | BindingFlags.Instance;
        private readonly System.Collections.Generic.List<UnityEngine.Object> _cleanup = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup) if (o != null) UnityEngine.Object.DestroyImmediate(o);
            _cleanup.Clear();
        }

        private T Track<T>(T o) where T : UnityEngine.Object { _cleanup.Add(o); return o; }

        // ── Test doubles ──────────────────────────────────────────────────

        private sealed class FakeSocketBackend : MonoBehaviour, ISocketBackend
        {
            public event Action<Component> PartEntered;
            public event Action<Component> PartExited;
            public event Action<Component> PartHoverEntered;
            public event Action<Component> PartHoverExited;

            public Transform AttachTransform { get; set; }
            public bool SocketEnabled { get; set; } = true;
            public Component AsComponent => this;
            public Func<Component, bool> InstalledPredicate { get; private set; }
            public int ForceReleaseCalls;

            public void SetAcceptancePredicate(Func<Component, bool> canAccept) => InstalledPredicate = canAccept;
            public void ForceRelease() => ForceReleaseCalls++;

            public void RaiseEntered(Component c)      => PartEntered?.Invoke(c);
            public void RaiseExited(Component c)       => PartExited?.Invoke(c);
            public void RaiseHoverEntered(Component c) => PartHoverEntered?.Invoke(c);
            public void RaiseHoverExited(Component c)  => PartHoverExited?.Invoke(c);
        }

        private sealed class FakeInteractor : MonoBehaviour, IPartInteractor
        {
            public event Action Grabbed { add { } remove { } }
            public event Action Released { add { } remove { } }
            public event Action HoverEntered { add { } remove { } }
            public event Action HoverExited { add { } remove { } }
            public bool IsGrabbed => false;
            public bool GrabEnabled { get; set; }
            public Component AsComponent => this;
            public int ForceReleaseCalls;
            public void ForceRelease() => ForceReleaseCalls++;
        }

        private (AssemblySocket socket, FakeSocketBackend backend) MakeSocket(string acceptsPartID = "Bolt")
        {
            var go = Track(new GameObject("Socket"));
            var backend = go.AddComponent<FakeSocketBackend>();   // added FIRST so Awake's GetComponent<ISocketBackend> finds it, not XRI

            var data = Track(ScriptableObject.CreateInstance<AssemblySocketData>());
            data.socketID = "S1"; data.acceptsPartID = acceptsPartID; data.role = SocketRole.Install;

            var socket = go.AddComponent<AssemblySocket>();
            typeof(AssemblySocket).GetField("_socketData", NonPublic).SetValue(socket, data);
            typeof(AssemblySocket).GetMethod("Awake", NonPublic).Invoke(socket, null);
            return (socket, backend);
        }

        private AssemblablePart MakePart(string partID)
        {
            var go = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
            go.AddComponent<Rigidbody>();
            go.AddComponent<FakeInteractor>();
            var data = Track(ScriptableObject.CreateInstance<AssemblyPartData>());
            data.partID = partID;
            var part = go.AddComponent<AssemblablePart>();
            typeof(AssemblablePart).GetField("_partData", NonPublic).SetValue(part, data);
            typeof(AssemblablePart).GetMethod("Awake", NonPublic).Invoke(part, null);
            return part;
        }

        // ── Backend resolution ──────────────────────────────────────────────

        [Test]
        public void Awake_UsesTheFakeBackend_NotXRI_WhenOneIsAlreadyPresent()
        {
            var (socket, backend) = MakeSocket();

            Assert.IsNotNull(backend.InstalledPredicate, "AssemblySocket must install its acceptance predicate into whichever backend it finds");
            // [RequireComponent(typeof(XRSocketInteractor))] still guarantees that component exists regardless of
            // backend — the thing that actually matters is that AssemblySocket does not ALSO add its own
            // XRISocketBackend on top of the one already present.
            Assert.IsNull(socket.GetComponent<XRISocketBackend>(), "a backend was already present, so AssemblySocket must not also add the XRI one");
        }

        // ── A non-XRI backend switches the XRI components off (they'd fight it for the part) ──

        [Test]
        public void SocketAwake_OtherBackend_DisablesTheXRSocketInteractor_ItStillCarries()
        {
            var (socket, _) = MakeSocket();
            Assert.IsFalse(socket.GetComponent<UnityEngine.XR.Interaction.Toolkit.Interactors.XRSocketInteractor>().enabled,
                           "XRI can't see a Meta hand holding a part — a live XRI socket would grab it out of the hand");
        }

        [Test]
        public void SocketAwake_XriBackend_LeavesTheXRSocketInteractorOn()
        {
            var go = Track(new GameObject("XriSocket"));
            var socket = go.AddComponent<AssemblySocket>();
            typeof(AssemblySocket).GetMethod("Awake", NonPublic).Invoke(socket, null);

            Assert.IsNotNull(go.GetComponent<XRISocketBackend>());
            Assert.IsTrue(go.GetComponent<UnityEngine.XR.Interaction.Toolkit.Interactors.XRSocketInteractor>().enabled);
        }

        private static AssemblablePart AwakePart(GameObject go)
        {
            var part = go.AddComponent<AssemblablePart>();
            typeof(AssemblablePart).GetMethod("Awake", NonPublic).Invoke(part, null);
            return part;
        }

        [Test]
        public void PartAwake_OtherBackend_DisablesALeftoverXRGrabInteractable()
        {
            var go = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
            go.AddComponent<Rigidbody>();
            go.AddComponent<FakeInteractor>();
            var grab = go.AddComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable>();

            AwakePart(go);

            Assert.IsFalse(grab.enabled);
        }

        [Test]
        public void PartAwake_XriOnly_LeavesTheXRGrabInteractableOn()
        {
            var go = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
            go.AddComponent<Rigidbody>();
            var grab = go.AddComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable>();

            AwakePart(go);

            Assert.IsNotNull(go.GetComponent<XRIPartBackend>());
            Assert.IsTrue(grab.enabled);
        }

        [Test]
        public void Awake_WiresAttachTransform_PreferringXRIAttachChild()
        {
            var (socket, backend) = MakeSocket();
            var snap = Track(new GameObject("Snap")).transform;
            typeof(AssemblySocket).GetField("_snapTransform", NonPublic).SetValue(socket, snap);

            // Re-run Awake with no XRIAttach child present: falls back to snapTransform.
            typeof(AssemblySocket).GetMethod("Awake", NonPublic).Invoke(socket, null);
            Assert.AreEqual(snap, backend.AttachTransform);
        }

        // ── Acceptance predicate (what SetAcceptancePredicate installs) ────

        [Test]
        public void Predicate_AcceptsAMatchingPart_RejectsAWrongPartID_RejectsANonPart()
        {
            var (socket, backend) = MakeSocket(acceptsPartID: "Bolt");
            var bolt = MakePart("Bolt");
            var cover = MakePart("Cover");
            var notAPart = Track(new GameObject("Plain")).transform;

            Assert.IsTrue(backend.InstalledPredicate(bolt.transform));
            Assert.IsFalse(backend.InstalledPredicate(cover.transform));
            Assert.IsFalse(backend.InstalledPredicate(notAPart));
        }

        [Test]
        public void Predicate_RejectsEverything_WhenTheSocketIsDisabledOrOccupied()
        {
            var (socket, backend) = MakeSocket();
            var bolt = MakePart("Bolt");

            backend.SocketEnabled = false;
            Assert.IsFalse(backend.InstalledPredicate(bolt.transform), "disabled socket");

            backend.SocketEnabled = true;
            socket.AcceptPart(bolt);
            Assert.IsTrue(socket.IsOccupied);
            var cover = MakePart("Bolt");   // a second part with the SAME accepted ID
            Assert.IsFalse(backend.InstalledPredicate(cover.transform), "already occupied");
        }

        // ── Event forwarding ────────────────────────────────────────────────

        [Test]
        public void PartEntered_CallsAcceptPart_SynchronouslyOccupyingTheSocket()
        {
            var (socket, backend) = MakeSocket();
            var bolt = MakePart("Bolt");

            backend.RaiseEntered(bolt.transform);

            Assert.IsTrue(socket.IsOccupied);
            Assert.AreSame(bolt, socket.Occupant);
        }

        [Test]
        public void PartEntered_WithNoAssemblablePart_IsIgnored()
        {
            var (socket, backend) = MakeSocket();
            var plain = Track(new GameObject("Plain")).transform;

            backend.RaiseEntered(plain);

            Assert.IsFalse(socket.IsOccupied);
        }

        [Test]
        public void PartExited_ReleasesTheOccupant_WhenNotFinalizingAndNotLocked()
        {
            var (socket, backend) = MakeSocket();
            var bolt = MakePart("Bolt");
            // Set the occupant directly rather than via RaiseEntered: StartCoroutine runs FinalizeSnap synchronously
            // up to its first yield, which sets _finalizingSnap = true and leaves it true for good in edit mode
            // (nothing resumes the coroutine past WaitForEndOfFrame here) — that would make this specific guard
            // untestable through the real AcceptPart path, not exercise the "plain exit" case this test is about.
            typeof(AssemblySocket).GetField("_occupant", NonPublic).SetValue(socket, bolt);

            backend.RaiseExited(bolt.transform);

            Assert.IsFalse(socket.IsOccupied, "a plain exit (not our own finalizing, not a locked occupant) releases the socket");
        }

        [Test]
        public void PartExited_IsIgnored_WhileFinalizingASnap()
        {
            var (socket, backend) = MakeSocket();
            var bolt = MakePart("Bolt");
            backend.RaiseEntered(bolt.transform);   // real path: synchronously sets _finalizingSnap = true (see note above)

            backend.RaiseExited(bolt.transform);

            Assert.IsTrue(socket.IsOccupied, "an exit fired by our own FinalizeSnap finishing XRI's drop must not release the socket");
        }

        [Test]
        public void HoverEvents_NotifyTheCandidatePart_WhenAcceptable()
        {
            var (socket, backend) = MakeSocket(acceptsPartID: "Bolt");
            var bolt = MakePart("Bolt");
            bolt.OnPartGrabbed();   // hover-range notifications only act while Grabbed
            Assert.AreEqual(AssemblyPartState.Grabbed, bolt.CurrentState);

            backend.RaiseHoverEntered(bolt.transform);
            Assert.AreEqual(AssemblyPartState.HoveringSocket, bolt.CurrentState);

            backend.RaiseHoverExited(bolt.transform);
            Assert.AreEqual(AssemblyPartState.Grabbed, bolt.CurrentState);
        }

        [Test]
        public void HoverEntered_IsIgnored_WhenTheSocketCannotAcceptTheCandidate()
        {
            var (socket, backend) = MakeSocket(acceptsPartID: "Bolt");
            var cover = MakePart("Cover");
            cover.OnPartGrabbed();

            backend.RaiseHoverEntered(cover.transform);

            Assert.AreEqual(AssemblyPartState.Grabbed, cover.CurrentState, "wrong part ID for this socket — must not enter HoveringSocket");
        }

        // ── Enable / disable / reset proxy to the backend ──────────────────

        [Test]
        public void IsEnabled_AndSetEnabled_ProxyToTheBackend()
        {
            var (socket, backend) = MakeSocket();

            socket.SetEnabled(false);
            Assert.IsFalse(socket.IsEnabled);
            Assert.IsFalse(backend.SocketEnabled);

            socket.SetEnabled(true);
            Assert.IsTrue(socket.IsEnabled);
            Assert.IsTrue(backend.SocketEnabled);
        }

        [Test]
        public void ResetSocket_ClearsOccupant_ForceReleasesTheBackend_AndReEnables()
        {
            var (socket, backend) = MakeSocket();
            var bolt = MakePart("Bolt");
            backend.RaiseEntered(bolt.transform);
            socket.SetEnabled(false);

            socket.ResetSocket();

            Assert.IsFalse(socket.IsOccupied);
            Assert.AreEqual(1, backend.ForceReleaseCalls);
            Assert.IsTrue(socket.IsEnabled, "reset always re-enables the socket");
        }

        // ── IAssemblable.ForceReleaseGrab (the other half of this seam — FinalizeSnap uses it) ──

        [Test]
        public void ForceReleaseGrab_ForwardsToThePartsInteractorBackend()
        {
            var part = MakePart("Bolt");
            var interactor = part.GetComponent<FakeInteractor>();

            part.ForceReleaseGrab();

            Assert.AreEqual(1, interactor.ForceReleaseCalls);
        }
    }
}
