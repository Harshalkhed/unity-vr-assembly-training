using System.Collections.Generic;
using NUnit.Framework;
using Oculus.Interaction;
using Oculus.Interaction.HandGrab;
using UnityEditor;
using UnityEngine;
using VRAssemblySDK.Editor;
using VRAssemblySDK.Editor.MetaISDK;
using VRAssemblySDK.Interaction.Backend.MetaISDK;

namespace VRAssemblySDK.Tests
{
    /// <summary>
    /// The setup wizard's Meta Hands wiring (MetaHandsSetup): what a part and a socket end up with, and that a
    /// re-run of the wizard re-configures instead of duplicating (Meta's grab Quick Action is not idempotent itself).
    /// </summary>
    public class MetaHandsSetupTests
    {
        private readonly List<Object> _cleanup = new();

        // The setup records Undo (as it must for the wizard — and Meta's Quick Action does too). After the run, the
        // Test Framework's PerformUndoTask reverts everything recorded; entries pointing at these objects, in a
        // test scene that no longer exists, made Unity assert "targetScene != nullptr" once per entry. Drop their
        // Undo history before destroying them so there is nothing stale left to revert.
        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup)
            {
                if (o == null) continue;
                if (o is GameObject go)
                    foreach (var c in go.GetComponentsInChildren<Component>(includeInactive: true))
                    {
                        Undo.ClearUndo(c);
                        Undo.ClearUndo(c.gameObject);
                    }
                Undo.ClearUndo(o);
                Object.DestroyImmediate(o);
            }
            _cleanup.Clear();
        }

        private (GameObject part, Transform attach) Part()
        {
            var part = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _cleanup.Add(part);
            part.name = "Bolt";
            var rb = part.AddComponent<Rigidbody>();
            rb.isKinematic = true; rb.useGravity = false;   // as the pipeline configures it

            var attach = new GameObject("AttachPoint").transform;
            attach.SetParent(part.transform, false);
            attach.localPosition = new Vector3(0f, 0.2f, 0f);
            return (part, attach);
        }

        private GameObject Socket()
        {
            var socket = new GameObject("Bolt_socket");
            _cleanup.Add(socket);
            socket.AddComponent<BoxCollider>().isTrigger = true;
            return socket;
        }

        [Test]
        public void IsRegistered_AndMakesMetaHandsTheDefaultBackend()
        {
            Assert.IsInstanceOf<MetaHandsSetup>(InteractionSetup.MetaHands);
            Assert.AreEqual(InteractionBackendKind.MetaHands, InteractionSetup.DefaultBackend);
        }

        [Test]
        public void WirePart_GivesTheHandGrab_SnapInteractor_AndBackend_AllPointingAtThePart()
        {
            var (part, attach) = Part();

            new MetaHandsSetup().WirePart(part, attach);

            var grabbable = part.GetComponent<Grabbable>();
            Assert.IsNotNull(grabbable);
            Assert.IsNotNull(part.GetComponent<ISDKPartBackend>());
            Assert.IsNotNull(part.GetComponentInChildren<HandGrabInteractable>(true), "hand grab from Meta's Quick Action");
            Assert.IsFalse(new SerializedObject(grabbable).FindProperty("_throwWhenUnselected").boolValue,
                           "parts must not be thrown on release — same as the XRI setup");

            var snap = part.transform.Find(MetaHandsSetup.SnapInteractorName).GetComponent<SnapInteractor>();
            Assert.AreSame(grabbable, snap.PointableElement);
            Assert.AreSame(part.GetComponent<Rigidbody>(), snap.Rigidbody);
            Assert.AreEqual(attach.position, snap.transform.position, "snaps from the part's AttachPoint, like XRI");
        }

        [Test]
        public void WirePart_RunTwice_ReconfiguresWithoutDuplicating()
        {
            var (part, attach) = Part();
            var setup = new MetaHandsSetup();

            setup.WirePart(part, attach);
            attach.localPosition = new Vector3(0f, 0.5f, 0f);   // bounds changed between wizard runs
            setup.WirePart(part, attach);

            Assert.AreEqual(1, part.GetComponentsInChildren<HandGrabInteractable>(true).Length);
            Assert.AreEqual(1, part.GetComponentsInChildren<SnapInteractor>(true).Length);
            Assert.AreEqual(1, part.GetComponents<ISDKPartBackend>().Length);
            Assert.AreEqual(1, part.GetComponents<Grabbable>().Length);
            Assert.AreEqual(attach.position, part.GetComponentInChildren<SnapInteractor>().transform.position, "re-aligned to the new AttachPoint");
        }

        [Test]
        public void WireSocket_AddsAKinematicRigidbody_AndTheSocketBackend_Idempotently()
        {
            var socket = Socket();
            var setup = new MetaHandsSetup();

            setup.WireSocket(socket);
            setup.WireSocket(socket);

            var rb = socket.GetComponent<Rigidbody>();
            Assert.AreEqual(1, socket.GetComponents<Rigidbody>().Length);
            Assert.IsTrue(rb.isKinematic);
            Assert.IsFalse(rb.useGravity);
            Assert.AreEqual(1, socket.GetComponents<ISDKSocketBackend>().Length);
            Assert.AreSame(rb, socket.GetComponent<SnapInteractable>().Rigidbody, "ISDK finds parts through this Rigidbody's trigger");
        }
    }
}
