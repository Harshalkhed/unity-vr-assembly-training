using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using VRAssemblySDK.Core;
using VRAssemblySDK.Events;
using VRAssemblySDK.Interaction.Backend;
using VRAssemblySDK.Sequence;

namespace VRAssemblySDK.Tests
{
    /// <summary>
    /// SequentialAssemblyController's prerequisite grab gating goes through the part's interaction backend, so it
    /// works on any backend (Meta ISDK hands as well as XRI). The parts here carry a fake backend and NO
    /// XRGrabInteractable — gating that reached for the XRI component directly would silently do nothing.
    /// </summary>
    public class SequentialGrabGatingTests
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
        private static void Set(object target, string field, object value) => target.GetType().GetField(field, NonPublic).SetValue(target, value);
        private static void Invoke(object target, string method) => target.GetType().GetMethod(method, NonPublic).Invoke(target, null);

        private sealed class FakeInteractor : MonoBehaviour, IPartInteractor
        {
            public event System.Action Grabbed { add { } remove { } }
            public event System.Action Released { add { } remove { } }
            public event System.Action HoverEntered { add { } remove { } }
            public event System.Action HoverExited { add { } remove { } }
            public bool IsGrabbed => false;
            public bool GrabEnabled { get; set; } = true;
            public Component AsComponent => this;
        }

        private (AssemblablePart part, FakeInteractor backend) Part(AssemblyPartData data)
        {
            var go = Track(new GameObject(data.partID));
            var backend = go.AddComponent<FakeInteractor>();
            var part = go.AddComponent<AssemblablePart>();
            Set(part, "_partData", data);
            Invoke(part, "Awake");
            return (part, backend);
        }

        private AssemblyPartData Data(string id, params string[] prereqs)
        {
            var d = Track(ScriptableObject.CreateInstance<AssemblyPartData>());
            d.partID = id;
            d.prerequisitePartIDs = new List<string>(prereqs);
            return d;
        }

        [Test]
        public void UnmetPrerequisite_GatesTheGrabThroughTheBackend_ThenUnlocksWhenItIsSnapped()
        {
            var baseData = Data("Base");
            var coverData = Data("Cover", "Base");
            var (_, baseBackend) = Part(baseData);
            var (_, coverBackend) = Part(coverData);

            var def = Track(ScriptableObject.CreateInstance<AssemblyDefinition>());
            def.parts = new List<AssemblyPartData> { baseData, coverData };

            var registry = Track(ScriptableObject.CreateInstance<AssemblyEventRegistry>());
            registry.onPartSnapped = Track(ScriptableObject.CreateInstance<PartSnappedEventChannel>());

            var controller = Track(new GameObject("Sequencer")).AddComponent<SequentialAssemblyController>();
            Set(controller, "_definition", def);
            Set(controller, "_events", registry);
            Invoke(controller, "Awake");
            Invoke(controller, "Start");

            Assert.IsTrue(baseBackend.GrabEnabled, "no prerequisites — grabbable");
            Assert.IsFalse(coverBackend.GrabEnabled, "Base not placed yet — Cover must not be grabbable");

            registry.onPartSnapped.Raise(new PartSnappedPayload { PartID = "Base", SocketID = "S_Base" });

            Assert.IsTrue(coverBackend.GrabEnabled, "prerequisite met — Cover unlocked through its backend");
        }

        // ── Desktop frontend reads the same gate ─────────────────────────────

        private static bool DesktopCanPick(AssemblablePart part) =>
            (bool)typeof(VRAssemblySDK.Desktop.DesktopAssemblyController)
                .GetMethod("IsGrabbable", BindingFlags.NonPublic | BindingFlags.Static)
                .Invoke(null, new object[] { part });

        [Test]
        public void Desktop_FollowsTheBackendGate_WhateverTheBackendIs()
        {
            var (part, backend) = Part(Data("Cover"));

            backend.GrabEnabled = false;
            Assert.IsFalse(DesktopCanPick(part), "gated by sequencing — the mouse must not pick it up either");

            backend.GrabEnabled = true;
            Assert.IsTrue(DesktopCanPick(part));
        }

        [Test]
        public void Desktop_PartWithNoBackend_HasNoGate_AndStaysPickable()
        {
            var go = Track(new GameObject("DesktopOnly"));
            var part = go.AddComponent<AssemblablePart>();
            Set(part, "_partData", Data("DesktopOnly"));
            Invoke(part, "Awake");   // warns: no backend — expected for desktop-only content

            Assert.IsTrue(part.GrabEnabled);
            Assert.IsTrue(DesktopCanPick(part));
        }
    }
}
